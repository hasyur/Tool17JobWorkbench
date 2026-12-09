using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Tool17
{
    public sealed partial class WorkbenchForm
    {
        private const int PageReadBudgetSeconds = 20;
        private const int PageReadPollDelayMilliseconds = 500;
        private const int SearchScrollQuietSeconds = 3;
        private bool _browserReady;
        private string _collectorScript;
        private string _expectedNavigationUrl;
        private int _currentHttpDenialCode;
        private string _currentHttpDenialUrl;
        private CancellationTokenSource _syncCancellation;
        private CancellationTokenSource _openedJobCheck;
        private bool _paginationClickInProgress;
        private readonly string _browserDataFolder;

        private async Task InitializeBrowserAsync()
        {
            try
            {
                string localRuntime = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebView2Runtime");
                if (Directory.Exists(localRuntime) && !File.Exists(Path.Combine(localRuntime, "msedgewebview2.exe")))
                    throw new FileNotFoundException("WebView2Runtime 目录缺少 msedgewebview2.exe，请放入完整的固定版运行时。");
                Directory.CreateDirectory(_browserDataFolder);
                _browser.CreationProperties = new CoreWebView2CreationProperties
                {
                    UserDataFolder = _browserDataFolder,
                    BrowserExecutableFolder = Directory.Exists(localRuntime) ? localRuntime : null
                };
                await _browser.EnsureCoreWebView2Async();
                CoreWebView2 core = _browser.CoreWebView2;
                core.NavigationStarting += Browser_NavigationStarting;
                core.SourceChanged += Browser_SourceChanged;
                core.NewWindowRequested += Browser_NewWindowRequested;
                core.WebResourceResponseReceived += Browser_WebResourceResponseReceived;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsWebMessageEnabled = false;
                _collectorScript = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "BossCollector.js"), Encoding.UTF8);
                _browserReady = true;
                OpenBossSearch();
                SetStatus("内置 BOSS 网页已就绪。请在“BOSS 网页”标签登录，再启动更新。", false);
            }
            catch (Exception ex)
            {
                _browserReady = false;
                SetStatus("内置浏览器初始化失败：" + ex.Message +
                    "。请检查程序目录的 WebView2Runtime 或系统已有的 WebView2 Runtime。", false);
            }
        }

        private void Browser_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (_openedJobCheck != null && !IsExpectedNavigation(e.Uri, _expectedNavigationUrl)) _openedJobCheck.Cancel();
            Uri uri;
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out uri) || !IsBossHost(uri.Host))
            {
                if (_isSyncing && _syncCancellation != null) _syncCancellation.Cancel();
                e.Cancel = true;
                SetStatus("已拦截非 BOSS 域名的页面跳转", false);
                return;
            }
            bool allowedPaginationNavigation = _paginationClickInProgress && IsBossSearchPageUrl(uri);
            if (_isSyncing && _syncCancellation != null && !IsExpectedNavigation(uri.AbsoluteUri, _expectedNavigationUrl) &&
                !IsLoginOrChallengeUrl(uri) && !allowedPaginationNavigation)
            {
                _syncCancellation.Cancel();
                SetStatus("检测到同步期间手动切换了 BOSS 页面，已停止本轮采集", false);
            }
            _browserAddress.Text = uri.AbsoluteUri;
        }

        private void Browser_SourceChanged(object sender, CoreWebView2SourceChangedEventArgs e)
        {
            if (_browser.CoreWebView2 != null) _browserAddress.Text = _browser.CoreWebView2.Source;
        }

        private void Browser_NewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            Uri uri;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out uri) && IsBossHost(uri.Host))
            {
                e.Handled = true;
                _browser.CoreWebView2.Navigate(uri.AbsoluteUri);
            }
            else
            {
                e.Handled = true;
                SetStatus("已拦截从 BOSS 页面打开非 BOSS 域名的弹窗", false);
            }
        }

        private void Browser_WebResourceResponseReceived(object sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
        {
            if (!_isSyncing || e.Response == null) return;
            int statusCode = e.Response.StatusCode;
            if (statusCode != 403 && statusCode != 429) return;
            Uri uri;
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out uri) || !IsBossHost(uri.Host)) return;
            if (!IsExpectedPath(uri, _expectedNavigationUrl) && !IsLoginOrChallengeUrl(uri)) return;
            _currentHttpDenialCode = statusCode;
            _currentHttpDenialUrl = uri.AbsoluteUri;
        }

        private void OpenBossSearch()
        {
            if (!_browserReady || _browser.CoreWebView2 == null) return;
            UserSettings settings = _store.Data.Settings ?? UserSettings.CreateDefault();
            string term = settings.SearchTerms == null || settings.SearchTerms.Count == 0 ? "AI应用开发" : settings.SearchTerms[0];
            string url = BuildSearchUrl(settings, term);
            _browser.CoreWebView2.Navigate(url);
            _browserAddress.Text = url;
        }

        private void NavigateBrowserAddress()
        {
            if (!_browserReady || _browser.CoreWebView2 == null) return;
            Uri uri;
            if (!Uri.TryCreate(_browserAddress.Text.Trim(), UriKind.Absolute, out uri) || !IsBossHost(uri.Host))
            {
                MessageBox.Show(this, "这里只能打开 BOSS 直聘网页（zhipin.com 域名）。", "网页地址", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _browser.CoreWebView2.Navigate(uri.AbsoluteUri);
        }

        private async Task StartSyncAsync(bool userInitiated)
        {
            if (_isSyncing) return;
            if (!SaveSettingsFromFields(false)) return;
            if (!_browserReady || _browser.CoreWebView2 == null)
            {
                _mainTabs.SelectedTab = _browserPage;
                _lanCollectionStatus = "内置浏览器尚未就绪；请稍后重试或检查 WebView2 Runtime。";
                SetStatus(_lanCollectionStatus, false);
                return;
            }

            if (_openedJobCheck != null) _openedJobCheck.Cancel();
            _syncCancellation = new CancellationTokenSource();
            CancellationToken token = _syncCancellation.Token;
            UpdateButtonState(true);
            SetStatus("正在开始采集。", false);
            if (userInitiated) _store.Data.SyncPaused = false;
            DateTime syncStartedUtc = DateTime.UtcNow;
            _store.Data.LastSyncAttemptUtc = syncStartedUtc;
            try { _store.Save(); }
            catch (Exception ex) { SetStatus("无法保存本次尝试时间：" + ex.Message + "；继续本轮更新。", false); }
            UserSettings settings = _store.Data.Settings;
            List<JobRecord> rawBatch = new List<JobRecord>();
            int searchPages = 0;
            int listed = 0;
            int scrollLoaded = 0;
            int detailRead = 0;
            int offlineCount = 0;
            int missingDetailCount = 0;
            bool pauseOnBrowser = false;
            TabPage returnTab = _mainTabs.SelectedTab;
            try
            {
                _mainTabs.SelectedTab = _browserPage;
                for (int i = 0; i < settings.SearchTerms.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    string term = settings.SearchTerms[i];
                    string pageUrl = BuildSearchUrl(settings, term);
                    HashSet<string> visitedPageUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    HashSet<string> seenPageSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    int pagesForTerm = 0;
                    CollectorResult pendingResult = null;
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        CollectorResult result;
                        if (pendingResult != null)
                        {
                            result = pendingResult;
                            pendingResult = null;
                            pageUrl = String.IsNullOrWhiteSpace(result.PageUrl) ? pageUrl : result.PageUrl;
                        }
                        else
                        {
                            string pageKey = PageVisitKey(pageUrl);
                            if (!visitedPageUrls.Add(pageKey)) break;
                            pagesForTerm++;
                            SetStatus("正在搜索 " + (i + 1) + "/" + settings.SearchTerms.Count + "：" + term + "（第 " + pagesForTerm + " 页）", false);
                            result = await NavigateAndReadUrlAsync(pageUrl, token);
                        }
                        if (result.State == "blocked")
                        {
                            pauseOnBrowser = true;
                            throw new SyncPauseException(result.Message);
                        }
                        if (result.State == "unsupported" || result.State == "loading")
                        {
                            pauseOnBrowser = true;
                            throw new SyncPauseException("搜索“" + term + "”未能确认读取成功：" + result.Message);
                        }
                        if (result.State == "empty")
                        {
                            searchPages++;
                            break;
                        }
                        if (result.State != "ok" || result.PageType != "list" || result.Jobs == null || result.Jobs.Count == 0)
                        {
                            pauseOnBrowser = true;
                            throw new SyncPauseException("搜索“" + term + "”没有返回可确认的职位卡片；本轮不写入结果。");
                        }
                        if (!String.IsNullOrWhiteSpace(result.PageUrl)) visitedPageUrls.Add(PageVisitKey(result.PageUrl));
                        Dictionary<string, JobRecord> pageJobs = new Dictionary<string, JobRecord>(StringComparer.OrdinalIgnoreCase);
                        CollectSearchCards(result, pageJobs, term, syncStartedUtc);
                        int initialCardCount = pageJobs.Count;
                        SetStatus("正在下滚搜索“" + term + "”（第 " + pagesForTerm + " 页）", false);
                        result = await ReadScrolledSearchPageAsync(result, pageJobs, term, syncStartedUtc, token);
                        string pageSignature = String.Join("|", pageJobs.Keys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase));
                        if (pageSignature.Length > 0 && !seenPageSignatures.Add(pageSignature)) break;
                        searchPages++;
                        listed += pageJobs.Count;
                        scrollLoaded += pageJobs.Count - initialCardCount;
                        rawBatch.AddRange(pageJobs.Values);

                        if (String.IsNullOrWhiteSpace(result.NextPageUrl))
                        {
                            if (!result.CanClickNextPage) break;
                            pendingResult = await ClickNextPageAndReadAsync(pageJobs, result.PageUrl, term, syncStartedUtc, token);
                            pageUrl = String.IsNullOrWhiteSpace(pendingResult.PageUrl) ? pageUrl : pendingResult.PageUrl;
                            pagesForTerm++;
                            continue;
                        }
                        string nextPageUrl;
                        if (!JobRules.TryValidateNextSearchPage(String.IsNullOrWhiteSpace(result.PageUrl) ? pageUrl : result.PageUrl, result.NextPageUrl, out nextPageUrl))
                        {
                            pauseOnBrowser = true;
                            throw new SyncPauseException("搜索“" + term + "”发现无法确认的分页地址；本轮已停止并保留旧结果。");
                        }
                        if (visitedPageUrls.Contains(PageVisitKey(nextPageUrl))) break;
                        pageUrl = nextPageUrl;
                    }
                }
                if (returnTab != null && _mainTabs.SelectedTab == _browserPage) _mainTabs.SelectedTab = returnTab;

                token.ThrowIfCancellationRequested();
                List<JobRecord> staged = new List<JobRecord>();
                JobRules.MergeBatch(staged, rawBatch, syncStartedUtc, settings);
                List<JobRecord> detailTargets = JobRules.SelectDetailTargets(staged,
                    _store.Data.Jobs ?? new List<JobRecord>(), syncStartedUtc, settings, recheckUnlistedReviews: userInitiated);
                HashSet<string> listedKeys = new HashSet<string>(staged.Select(JobRules.GetStableKey), StringComparer.OrdinalIgnoreCase);
                List<JobRecord> historyDetailUpdates = new List<JobRecord>();
                Dictionary<string, DateTime> historySeenTimes = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < detailTargets.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    JobRecord selected = detailTargets[i];
                    bool hasCurrentListing = listedKeys.Contains(JobRules.GetStableKey(selected));
                    JobRecord candidate = hasCurrentListing ? selected : CloneRecord(selected);
                    if (String.IsNullOrWhiteSpace(candidate.Url) || !IsBossUrl(candidate.Url))
                    {
                        candidate.DetailStatus = "missing";
                        JobRules.Evaluate(candidate, settings);
                        continue;
                    }
                    SetStatus("正在读取详情 " + (i + 1) + "/" + detailTargets.Count + "：" + candidate.Title, false);
                    CollectorResult detail = await NavigateAndReadUrlAsync(candidate.Url, token, candidate);
                    if (detail.State == "blocked")
                    {
                        pauseOnBrowser = true;
                        throw new SyncPauseException(detail.Message);
                    }
                    if (!hasCurrentListing)
                    {
                        historySeenTimes[JobRules.GetStableKey(candidate)] = candidate.LastSeenUtc;
                        historyDetailUpdates.Add(candidate);
                    }
                    if (IsMissingJobPage(candidate, detail))
                    {
                        JobRules.RecordMissingDetailPage(candidate, DateTime.UtcNow);
                        missingDetailCount++;
                        continue;
                    }
                    if (detail.State == "offline" && detail.PageType == "detail" && IsExpectedJobPage(candidate, detail.PageUrl))
                    {
                        candidate.Availability = "offline";
                        candidate.LastDetailAvailability = "offline";
                        candidate.LastDetailCheckedUtc = DateTime.UtcNow;
                        JobRules.Evaluate(candidate, settings);
                        offlineCount++;
                        continue;
                    }
                    if (detail.State != "ok" || detail.PageType != "detail" || detail.Jobs == null || detail.Jobs.Count != 1)
                    {
                        pauseOnBrowser = true;
                        throw new SyncPauseException("职位详情页无法确认读取；本轮未保存部分结果：" + detail.Message);
                    }
                    candidate.Availability = "active";
                    CapturedJob details = detail.Jobs[0];
                    if (!String.IsNullOrWhiteSpace(candidate.JobId) && !String.IsNullOrWhiteSpace(details.JobId) &&
                        !String.Equals(candidate.JobId, details.JobId, StringComparison.OrdinalIgnoreCase))
                    {
                        pauseOnBrowser = true;
                        throw new SyncPauseException("详情页职位 ID 与列表卡片不一致；本轮已停止并保留旧结果。");
                    }
                    if (!IsExpectedJobPage(candidate, detail.PageUrl))
                    {
                        pauseOnBrowser = true;
                        throw new SyncPauseException("详情页地址与原职位链接不一致；本轮已停止并保留旧结果。");
                    }
                    MergeDetail(candidate, details, hasCurrentListing);
                    JobRules.ObserveRecruiterActivity(candidate, details.RecruiterActivityText, detail.ObservedUtc);
                    candidate.LastDetailAvailability = "active";
                    candidate.LastDetailCheckedUtc = DateTime.UtcNow;
                    candidate.DetailHadCurrentListing = hasCurrentListing;
                    candidate.ListingSalaryAtDetailCheck = hasCurrentListing ? candidate.ListingSalaryText : String.Empty;
                    candidate.DetailStatus = String.IsNullOrWhiteSpace(details.Description) ? "missing" : "read";
                    JobRules.Evaluate(candidate, settings);
                    detailRead++;
                }

                token.ThrowIfCancellationRequested();
                List<JobRecord> previous = _store.Data.Jobs;
                DateTime? previousSync = _store.Data.LastSyncUtc;
                string previousStatus = _store.Data.LastStatus;
                string previousCollectionStatus = _store.Data.LastCollectionStatus;
                DateTime? previousStatusAt = _store.Data.LastStatusAtUtc;
                List<JobRecord> working = (previous ?? new List<JobRecord>()).Select(CloneRecord).ToList();
                List<JobRecord> updates = staged.Concat(historyDetailUpdates).ToList();
                int addedCount = JobRules.MergeBatch(working, updates, DateTime.UtcNow, settings);
                foreach (JobRecord updated in historyDetailUpdates)
                {
                    JobRecord destination = working.FirstOrDefault(x => String.Equals(JobRules.GetStableKey(x), JobRules.GetStableKey(updated), StringComparison.OrdinalIgnoreCase));
                    DateTime lastSeen;
                    if (destination != null && historySeenTimes.TryGetValue(JobRules.GetStableKey(updated), out lastSeen))
                        destination.LastSeenUtc = lastSeen;
                }
                _store.Data.Jobs = working;
                _store.Data.LastSyncUtc = DateTime.UtcNow;
                _store.Data.SyncPaused = false;
                string done = "更新完成：搜索 " + searchPages + " 个列表页，读取 " + listed + " 张职位卡，详情 " + detailRead + " 条、确认下线 " + offlineCount + " 条；新增 " + addedCount + " 条。";
                if (scrollLoaded > 0) done += "其中 " + scrollLoaded + " 张职位卡为下滚后加载。";
                if (missingDetailCount > 0) done += "已记录 " + missingDetailCount + " 条详情页不存在的职位。";
                _store.Data.LastStatus = done;
                _store.Data.LastCollectionStatus = done;
                _store.Data.LastStatusAtUtc = DateTime.UtcNow;
                try { _store.Save(); }
                catch
                {
                    _store.Data.Jobs = previous;
                    _store.Data.LastSyncUtc = previousSync;
                    _store.Data.LastStatus = previousStatus;
                    _store.Data.LastCollectionStatus = previousCollectionStatus;
                    _store.Data.LastStatusAtUtc = previousStatusAt;
                    throw;
                }
                RefreshAllViews();
                SetStatus(done, false);
            }
            catch (OperationCanceledException)
            {
                PersistFailureStatus("本轮更新已停止；未提交部分结果，原有职位保留。", false);
            }
            catch (SyncPauseException ex)
            {
                _store.Data.SyncPaused = true;
                PersistFailureStatus(ex.Message + " 原有结果已保留。", false);
                _mainTabs.SelectedTab = _browserPage;
            }
            catch (Exception ex)
            {
                PersistFailureStatus("本轮更新失败：" + ex.Message + " 原有结果已保留。", false);
                if (pauseOnBrowser) _mainTabs.SelectedTab = _browserPage;
            }
            finally
            {
                if (!pauseOnBrowser && !_store.Data.SyncPaused && returnTab != null && _mainTabs.SelectedTab == _browserPage)
                    _mainTabs.SelectedTab = returnTab;
                UpdateButtonState(false);
                if (_syncCancellation != null) _syncCancellation.Dispose();
                _syncCancellation = null;
                UpdateNextUpdateLabel();
            }
        }

        private void StopSync()
        {
            if (_syncCancellation != null) _syncCancellation.Cancel();
        }

        private void ScheduleTimer_Tick(object sender, EventArgs e)
        {
            DateTime nowUtc = DateTime.UtcNow;
            if (JobRules.GetChinaDate(nowUtc) != _activityViewsDate) RefreshActivityViews(nowUtc);
            if (_isSyncing || _store == null || _store.Data == null || _store.Data.Settings == null || _store.Data.SyncPaused) return;
            if (!_store.Data.Settings.AutoSync || !_store.Data.LastSyncUtc.HasValue) return;
            DateTime scheduleBase = _store.Data.LastSyncAttemptUtc.HasValue && _store.Data.LastSyncAttemptUtc.Value > _store.Data.LastSyncUtc.Value
                ? _store.Data.LastSyncAttemptUtc.Value : _store.Data.LastSyncUtc.Value;
            DateTime due = scheduleBase.AddHours(_store.Data.Settings.SyncIntervalHours);
            if (nowUtc >= due)
            {
                Task ignored = StartSyncAsync(false);
            }
        }

        private async Task CheckOpenedJobAsync(JobRecord job)
        {
            if (_openedJobCheck != null) _openedJobCheck.Cancel();
            using (CancellationTokenSource check = new CancellationTokenSource())
            {
                _openedJobCheck = check;
                try
                {
                    CollectorResult detail = await NavigateAndReadUrlAsync(job.Url, check.Token, job);
                    check.Token.ThrowIfCancellationRequested();
                    if (!IsMissingJobPage(job, detail)) return;

                    List<JobRecord> jobs = _store.Data.Jobs;
                    int index = jobs.FindIndex(current => String.Equals(JobRules.GetStableKey(current), JobRules.GetStableKey(job), StringComparison.OrdinalIgnoreCase) &&
                        String.Equals(current.Url, job.Url, StringComparison.Ordinal));
                    if (index < 0) return;
                    JobRecord previous = jobs[index];
                    string missingMessage = "BOSS 职位详情页不存在：" + previous.Title;
                    if ("offline".Equals(previous.Availability, StringComparison.OrdinalIgnoreCase))
                    {
                        SetStatus(missingMessage, false);
                        return;
                    }
                    JobRecord updated = CloneRecord(previous);
                    JobRules.RecordMissingDetailPage(updated, DateTime.UtcNow);
                    JobRules.Evaluate(updated, _store.Data.Settings);
                    jobs[index] = updated;
                    try { _store.Save(); }
                    catch (Exception ex)
                    {
                        jobs[index] = previous;
                        SetStatus("BOSS 职位详情页不存在，核验结果保存失败：" + ex.Message, false);
                        return;
                    }
                    RefreshAllViews();
                    SetStatus(missingMessage, false);
                }
                catch (OperationCanceledException) { }
                catch (SyncPauseException)
                {
                    if (!check.IsCancellationRequested && !IsDisposed)
                        SetStatus("BOSS 暂时限制访问原职位页面，请在内置网页查看提示。", false);
                }
                catch (Exception ex)
                {
                    if (!check.IsCancellationRequested && !IsDisposed)
                        SetStatus("未能核验原职位链接：" + ex.Message, false);
                }
                finally
                {
                    if (_openedJobCheck == check) _openedJobCheck = null;
                }
            }
        }

        private async Task<CollectorResult> NavigateAndReadUrlAsync(string url, CancellationToken token, JobRecord job = null)
        {
            _expectedNavigationUrl = url;
            _currentHttpDenialCode = 0;
            _currentHttpDenialUrl = String.Empty;
            CoreWebView2NavigationCompletedEventArgs navigation = await NavigateTrackedAsync(url, token);
            ThrowIfExplicitHttpDenial();
            int statusCode = navigation.HttpStatusCode;
            string pageUrl = _browser.CoreWebView2.Source;
            if (statusCode == 403 || statusCode == 429)
                throw CreateHttpDenialException(statusCode, pageUrl);
            if ((statusCode == 404 || statusCode == 410) && IsExpectedJobPage(job, pageUrl))
                return new CollectorResult { State = JobRules.DetailPageNotFound, PageType = "detail", PageUrl = pageUrl };
            if (!navigation.IsSuccess || statusCode >= 400)
            {
                string pageName = job == null ? "搜索页" : "职位详情页";
                string error = statusCode >= 400 ? "HTTP " + statusCode : navigation.WebErrorStatus.ToString();
                throw new IOException("BOSS " + pageName + "打开失败（" + error + "）");
            }
            CollectorResult result = await WaitForPageAsync(1800,
                page => page.State != "loading" && page.State != "unsupported", token);
            return result ?? new CollectorResult
            {
                State = "unsupported",
                Message = "网页已打开，等待 " + PageReadBudgetSeconds + " 秒后仍未识别到" + (job == null ? "职位列表。" : "职位详情。")
            };
        }

        private async Task<CollectorResult> ReadScrolledSearchPageAsync(CollectorResult page, Dictionary<string, JobRecord> pageJobs,
            string term, DateTime observedUtc, CancellationToken token)
        {
            string pageKey = PageVisitKey(page.PageUrl);
            Stopwatch quiet = Stopwatch.StartNew();
            Stopwatch waitingAtBottom = Stopwatch.StartNew();
            while (true)
            {
                token.ThrowIfCancellationRequested();
                ThrowIfExplicitHttpDenial();
                string scrolled = await _browser.CoreWebView2.ExecuteScriptAsync("window.Tool17Collector && window.Tool17Collector.scrollList()");
                token.ThrowIfCancellationRequested();
                ThrowIfExplicitHttpDenial();
                if (scrolled == "\"hidden\"") throw new IOException("BOSS 网页隐藏时无法触发后续岗位加载，请保持工作台和 BOSS 网页可见后再更新。");
                if (scrolled == "true")
                {
                    quiet.Restart();
                    waitingAtBottom.Restart();
                }
                else if (page.ListLoading)
                {
                    if (waitingAtBottom.Elapsed.TotalSeconds >= PageReadBudgetSeconds)
                        throw new SyncPauseException("搜索“" + term + "”下滚后仍在加载职位，已超过等待时间。");
                    quiet.Restart();
                }
                else if (quiet.Elapsed.TotalSeconds >= SearchScrollQuietSeconds)
                {
                    return page;
                }

                page = await WaitForPageAsync(PageReadPollDelayMilliseconds, candidate =>
                {
                    if (candidate.State == "blocked") throw new SyncPauseException(candidate.Message);
                    if (!String.Equals(PageVisitKey(candidate.PageUrl), pageKey, StringComparison.OrdinalIgnoreCase))
                        throw new SyncPauseException("搜索“" + term + "”下滚时网页地址变化。");
                    return candidate.State == "ok" && candidate.PageType == "list" && candidate.Jobs != null && candidate.Jobs.Count > 0;
                }, token);
                if (page == null)
                    throw new SyncPauseException("搜索“" + term + "”下滚后未能重新确认职位列表。");
                int count = pageJobs.Count;
                CollectSearchCards(page, pageJobs, term, observedUtc);
                if (pageJobs.Count > count)
                {
                    quiet.Restart();
                    waitingAtBottom.Restart();
                }
            }
        }

        private async Task<CollectorResult> ClickNextPageAndReadAsync(IReadOnlyDictionary<string, JobRecord> previousJobs, string currentUrl,
            string term, DateTime observedUtc, CancellationToken token)
        {
            _paginationClickInProgress = true;
            try
            {
                token.ThrowIfCancellationRequested();
                ThrowIfExplicitHttpDenial();
                string clicked = await _browser.CoreWebView2.ExecuteScriptAsync("window.Tool17Collector && window.Tool17Collector.clickNextPage()");
                token.ThrowIfCancellationRequested();
                ThrowIfExplicitHttpDenial();
                if (!String.Equals((clicked ?? String.Empty).Trim().Trim('"'), "true", StringComparison.OrdinalIgnoreCase))
                    throw new SyncPauseException("下一页按钮已变化或不可用；本轮停止并保留旧结果。");

                string currentKey = PageVisitKey(currentUrl);
                CollectorResult page = await WaitForPageAsync(PageReadPollDelayMilliseconds, result =>
                {
                    if (result.State == "blocked") return true;
                    bool urlChanged = !String.IsNullOrWhiteSpace(result.PageUrl) &&
                        !String.Equals(PageVisitKey(result.PageUrl), currentKey, StringComparison.OrdinalIgnoreCase);
                    if (urlChanged)
                    {
                        string validatedUrl;
                        if (!JobRules.TryValidateNextSearchPage(currentUrl, result.PageUrl, out validatedUrl))
                            throw new SyncPauseException("下一页按钮打开了不同的搜索地址；本轮停止并保留旧结果。");
                        _expectedNavigationUrl = validatedUrl;
                    }
                    if (result.State == "empty" || result.State == "offline" || result.State == "not_found") return true;
                    if (result.State != "ok" || result.PageType != "list" || result.Jobs == null || result.Jobs.Count == 0) return false;
                    // The previous cards can still be visible after the address changes.
                    return result.Jobs.Select(capture => CreateRecord(capture, term, observedUtc))
                        .Any(record => record != null && !previousJobs.ContainsKey(JobRules.GetStableKey(record)));
                }, token, retryReadErrors: true);
                if (page == null)
                    throw new SyncPauseException("点击下一页后已等待 " + PageReadBudgetSeconds + " 秒，仍未能确认职位列表发生变化。");
                if (page.State == "ok" && !String.IsNullOrWhiteSpace(page.PageUrl)) _expectedNavigationUrl = page.PageUrl;
                return page;
            }
            finally
            {
                _paginationClickInProgress = false;
            }
        }

        private async Task<CollectorResult> WaitForPageAsync(int initialDelayMilliseconds, Func<CollectorResult, bool> canUsePage,
            CancellationToken token, bool retryReadErrors = false)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            TimeSpan budget = TimeSpan.FromSeconds(PageReadBudgetSeconds);
            TimeSpan delay = TimeSpan.FromMilliseconds(initialDelayMilliseconds);
            while (elapsed.Elapsed < budget)
            {
                TimeSpan remaining = budget - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero) break;
                await Task.Delay(delay < remaining ? delay : remaining, token);
                delay = TimeSpan.FromMilliseconds(PageReadPollDelayMilliseconds);
                token.ThrowIfCancellationRequested();
                ThrowIfExplicitHttpDenial();
                remaining = budget - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero) break;

                Task<CollectorResult> reading = ReadCurrentPageAsync();
                using (CancellationTokenSource readTimeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    if (await Task.WhenAny(reading, Task.Delay(remaining, readTimeout.Token)) != reading)
                    {
                        // WebView2 script execution cannot be cancelled once it has started.
                        Task ignored = reading.ContinueWith(faulted => { Exception error = faulted.Exception; },
                            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                        break;
                    }
                    readTimeout.Cancel();
                }

                token.ThrowIfCancellationRequested();
                ThrowIfExplicitHttpDenial();
                CollectorResult result;
                try { result = await reading; }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    if (!retryReadErrors) throw;
                    continue;
                }
                if (canUsePage(result)) return result;
            }

            token.ThrowIfCancellationRequested();
            ThrowIfExplicitHttpDenial();
            return null;
        }

        private async Task<CoreWebView2NavigationCompletedEventArgs> NavigateTrackedAsync(string url, CancellationToken token)
        {
            CoreWebView2 core = _browser.CoreWebView2;
            ulong? navigationId = null;
            TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs> completion = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>();
            EventHandler<CoreWebView2NavigationStartingEventArgs> starting = delegate(object sender, CoreWebView2NavigationStartingEventArgs args)
            {
                if (!navigationId.HasValue && !args.IsRedirected && IsExpectedNavigation(args.Uri, url))
                    navigationId = args.NavigationId;
            };
            EventHandler<CoreWebView2NavigationCompletedEventArgs> completed = delegate(object sender, CoreWebView2NavigationCompletedEventArgs args)
            {
                if (navigationId == args.NavigationId)
                    completion.TrySetResult(args);
            };
            core.NavigationStarting += starting;
            core.NavigationCompleted += completed;
            try
            {
                token.ThrowIfCancellationRequested();
                core.Navigate(url);
                Task timeout = Task.Delay(TimeSpan.FromSeconds(45), token);
                Task finished = await Task.WhenAny(completion.Task, timeout);
                token.ThrowIfCancellationRequested();
                if (finished != completion.Task) throw new TimeoutException("等待 BOSS 网页加载超过 45 秒");
                return await completion.Task;
            }
            finally
            {
                core.NavigationStarting -= starting;
                core.NavigationCompleted -= completed;
            }
        }

        private async Task<CollectorResult> ReadCurrentPageAsync()
        {
            string json = await _browser.CoreWebView2.ExecuteScriptAsync(_collectorScript);
            DateTime observedUtc = DateTime.UtcNow;
            if (String.IsNullOrWhiteSpace(json) || json == "null")
                throw new InvalidDataException("页面采集脚本没有返回结果");
            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(CollectorResult));
            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                CollectorResult result = serializer.ReadObject(stream) as CollectorResult;
                if (result == null || String.IsNullOrWhiteSpace(result.State)) throw new InvalidDataException("无法读取页面采集状态");
                result.ObservedUtc = observedUtc;
                return result;
            }
        }

        private JobRecord CreateRecord(CapturedJob capture, string query, DateTime observedUtc)
        {
            if (capture == null || (String.IsNullOrWhiteSpace(capture.Title) && String.IsNullOrWhiteSpace(capture.Url))) return null;
            JobRecord record = new JobRecord();
            record.JobId = capture.JobId;
            record.Title = CleanField(capture.Title);
            record.Company = CleanField(capture.Company);
            record.SalaryText = CleanSalary(capture.SalaryText);
            record.ListingSalaryText = record.SalaryText;
            record.City = CleanField(capture.City);
            record.LocationText = CleanField(capture.LocationText);
            record.Experience = CleanField(capture.Experience);
            record.Education = CleanField(capture.Education);
            record.Url = NormalizeBossUrl(capture.Url);
            if (!String.IsNullOrWhiteSpace(record.Url)) record.SourceUrls.Add(record.Url);
            if (!String.IsNullOrWhiteSpace(query)) record.SearchTerms.Add(query);
            record.Description = CleanField(capture.Description);
            record.PublishDateText = CleanField(capture.PublishDateText);
            record.Availability = "active";
            record.ListingObservedThisSync = true;
            record.ListingTitleText = record.Title;
            record.ListingCompanyText = record.Company;
            record.ListingCityText = record.City;
            record.ListingLocationText = record.LocationText;
            record.ListingExperienceText = record.Experience;
            record.ListingEducationText = record.Education;
            record.ListingSummaryText = record.Description;
            record.ListingPublishDateText = record.PublishDateText;
            DateTime published;
            if (TryParsePublishedDate(record.PublishDateText, out published)) record.PublishedDateUtc = published;
            record.FirstObservedUtc = observedUtc;
            record.LastSeenUtc = observedUtc;
            record.DetailStatus = "preview";
            return record;
        }

        private void MergeDetail(JobRecord target, CapturedJob detail, bool hasCurrentListing)
        {
            if (!String.IsNullOrWhiteSpace(detail.Title)) target.Title = CleanField(detail.Title);
            if (!String.IsNullOrWhiteSpace(detail.Company)) target.Company = CleanField(detail.Company);
            string detailSalary = CleanSalary(detail.SalaryText);
            target.DetailSalaryText = IsSalaryPlaceholder(detailSalary) ? String.Empty : detailSalary;
            if (!String.IsNullOrWhiteSpace(target.DetailSalaryText))
                target.SalaryText = hasCurrentListing && !String.IsNullOrWhiteSpace(target.ListingSalaryText)
                    ? target.ListingSalaryText : target.DetailSalaryText;
            if (!String.IsNullOrWhiteSpace(detail.City)) target.City = CleanField(detail.City);
            if (!String.IsNullOrWhiteSpace(detail.LocationText)) target.LocationText = CleanField(detail.LocationText);
            if (!String.IsNullOrWhiteSpace(detail.Experience)) target.Experience = CleanField(detail.Experience);
            if (!String.IsNullOrWhiteSpace(detail.Education)) target.Education = CleanField(detail.Education);
            if (!String.IsNullOrWhiteSpace(detail.Description)) target.Description = CleanField(detail.Description);
            if (!String.IsNullOrWhiteSpace(detail.PublishDateText))
            {
                target.PublishDateText = CleanField(detail.PublishDateText);
                DateTime published;
                if (TryParsePublishedDate(target.PublishDateText, out published)) target.PublishedDateUtc = published;
            }
            string detailUrl = NormalizeBossUrl(detail.Url);
            if (!String.IsNullOrWhiteSpace(detailUrl) && !target.SourceUrls.Contains(detailUrl, StringComparer.OrdinalIgnoreCase)) target.SourceUrls.Add(detailUrl);
        }

        private static JobRecord CloneRecord(JobRecord source)
        {
            return new JobRecord
            {
                StableKey = source.StableKey,
                JobId = source.JobId,
                Title = source.Title,
                Company = source.Company,
                SalaryText = source.SalaryText,
                City = source.City,
                LocationText = source.LocationText,
                Experience = source.Experience,
                Education = source.Education,
                Url = source.Url,
                SourceUrls = new List<string>(source.SourceUrls ?? new List<string>()),
                SearchTerms = new List<string>(source.SearchTerms ?? new List<string>()),
                Description = source.Description,
                PublishDateText = source.PublishDateText,
                PublishedDateUtc = source.PublishedDateUtc,
                FirstObservedUtc = source.FirstObservedUtc,
                LastSeenUtc = source.LastSeenUtc,
                DetailStatus = source.DetailStatus,
                Decision = source.Decision,
                Evidence = new List<string>(source.Evidence ?? new List<string>()),
                Disposition = source.Disposition,
                DispositionAtUtc = source.DispositionAtUtc,
                SalaryMinK = source.SalaryMinK,
                SalaryMaxK = source.SalaryMaxK,
                ListingSalaryText = source.ListingSalaryText,
                DetailSalaryText = source.DetailSalaryText,
                LastDetailCheckedUtc = source.LastDetailCheckedUtc,
                LastDetailAvailability = source.LastDetailAvailability,
                RecruiterActivityText = source.RecruiterActivityText,
                RecruiterActivityObservedUtc = source.RecruiterActivityObservedUtc,
                Availability = source.Availability,
                DetailHadCurrentListing = source.DetailHadCurrentListing,
                ListingSalaryAtDetailCheck = source.ListingSalaryAtDetailCheck,
                ListingTitleText = source.ListingTitleText,
                ListingCompanyText = source.ListingCompanyText,
                ListingCityText = source.ListingCityText,
                ListingLocationText = source.ListingLocationText,
                ListingExperienceText = source.ListingExperienceText,
                ListingEducationText = source.ListingEducationText,
                ListingSummaryText = source.ListingSummaryText,
                ListingPublishDateText = source.ListingPublishDateText,
                ListingObservedThisSync = false
            };
        }

        private static string PageVisitKey(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return (url ?? String.Empty).Trim();
            return uri.Scheme.ToLowerInvariant() + "://" + uri.Host.ToLowerInvariant() + uri.AbsolutePath.ToLowerInvariant() +
                   "?" + NormalizeQuery(uri.Query);
        }

        private void CollectSearchCards(CollectorResult page, Dictionary<string, JobRecord> pageJobs, string term, DateTime observedUtc)
        {
            foreach (CapturedJob capture in page.Jobs)
            {
                JobRecord record = CreateRecord(capture, term, observedUtc);
                if (record == null) continue;
                JobRules.ObserveRecruiterActivity(record, capture.RecruiterActivityText, page.ObservedUtc);
                string key = JobRules.GetStableKey(record);
                JobRecord previous;
                if (pageJobs.TryGetValue(key, out previous) && previous.RecruiterActivityObservedUtc.HasValue && !record.RecruiterActivityObservedUtc.HasValue)
                    JobRules.ObserveRecruiterActivity(record, previous.RecruiterActivityText, previous.RecruiterActivityObservedUtc.Value);
                pageJobs[key] = record;
            }
        }

        private static bool IsExpectedJobPage(JobRecord candidate, string pageUrl)
        {
            if (candidate == null || !IsBossUrl(pageUrl)) return false;
            Uri page;
            if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out page) ||
                page.AbsolutePath.IndexOf("/job_detail/", StringComparison.OrdinalIgnoreCase) < 0) return false;
            string pageId = ExtractJobId(pageUrl);
            string expectedId = String.IsNullOrWhiteSpace(candidate.JobId) ? ExtractJobId(candidate.Url) : candidate.JobId;
            if (!String.IsNullOrWhiteSpace(expectedId))
                return String.Equals(expectedId, pageId, StringComparison.OrdinalIgnoreCase);
            return IsExpectedNavigation(pageUrl, candidate.Url);
        }

        private static bool IsMissingJobPage(JobRecord candidate, CollectorResult detail)
        {
            return detail.State == JobRules.DetailPageNotFound && detail.PageType == "detail" && IsExpectedJobPage(candidate, detail.PageUrl);
        }

        private static string ExtractJobId(string url)
        {
            Match match = Regex.Match(url ?? String.Empty, "/job_detail/([^/?#]+)", RegexOptions.IgnoreCase);
            return match.Success ? Regex.Replace(match.Groups[1].Value, "\\.html$", String.Empty, RegexOptions.IgnoreCase) : String.Empty;
        }

        private static string BuildSearchUrl(UserSettings settings, string term)
        {
            return "https://www.zhipin.com/web/geek/jobs?city=" + Uri.EscapeDataString(settings.CityCode) + "&query=" + Uri.EscapeDataString(term);
        }

        private static bool IsBossUrl(string url)
        {
            Uri uri;
            return Uri.TryCreate(url, UriKind.Absolute, out uri) && IsHttpScheme(uri.Scheme) && IsBossHost(uri.Host);
        }

        private static bool IsBossSearchPageUrl(Uri uri)
        {
            return uri != null && IsHttpScheme(uri.Scheme) && IsBossHost(uri.Host) &&
                   String.Equals(uri.AbsolutePath, "/web/geek/jobs", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsExpectedNavigation(string actualUrl, string expectedUrl)
        {
            Uri actual;
            Uri expected;
            if (!Uri.TryCreate(actualUrl, UriKind.Absolute, out actual) || !Uri.TryCreate(expectedUrl, UriKind.Absolute, out expected)) return false;
            if (!String.Equals(actual.AbsolutePath, expected.AbsolutePath, StringComparison.OrdinalIgnoreCase)) return false;
            return NormalizeQuery(actual.Query) == NormalizeQuery(expected.Query);
        }

        private static bool IsExpectedPath(Uri actual, string expectedUrl)
        {
            Uri expected;
            return actual != null && Uri.TryCreate(expectedUrl, UriKind.Absolute, out expected) &&
                String.Equals(actual.AbsolutePath, expected.AbsolutePath, StringComparison.OrdinalIgnoreCase);
        }

        private void ThrowIfExplicitHttpDenial()
        {
            if (_currentHttpDenialCode == 403 || _currentHttpDenialCode == 429)
                throw CreateHttpDenialException(_currentHttpDenialCode, _currentHttpDenialUrl);
        }

        private static SyncPauseException CreateHttpDenialException(int statusCode, string url)
        {
            return new SyncPauseException("BOSS 页面返回 HTTP " + statusCode + "（" + url + "）；已暂停自动更新，请在网页中确认账号/访问状态后手动重试。");
        }

        private static string NormalizeQuery(string query)
        {
            return String.Join("&", (query ?? String.Empty).TrimStart('?').Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray());
        }

        private static bool IsLoginOrChallengeUrl(Uri uri)
        {
            string path = (uri == null ? String.Empty : uri.AbsolutePath).ToLowerInvariant();
            return path.Contains("login") || path.Contains("passport") || path.Contains("verify") || path.Contains("security") || path.Contains("captcha");
        }

        private static string NormalizeBossUrl(string url)
        {
            if (String.IsNullOrWhiteSpace(url)) return String.Empty;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || !IsHttpScheme(uri.Scheme) || !IsBossHost(uri.Host)) return String.Empty;
            return uri.AbsoluteUri;
        }

        private static bool IsHttpScheme(string scheme)
        {
            return String.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        }

        private static string CleanField(string text)
        {
            return String.IsNullOrWhiteSpace(text) ? String.Empty : Regex.Replace(text, "\\s+", " ").Trim();
        }

        private static string CleanSalary(string text)
        {
            string value = CleanField(text);
            if (value == "元" || value == "K" || value == "登录查看" || value == "登录后查看") return String.Empty;
            return JobRules.NormalizeSalaryText(value);
        }

        private static bool IsSalaryPlaceholder(string text)
        {
            return String.IsNullOrWhiteSpace(text) || text == "元" || text == "K" ||
                   text.IndexOf("登录查看", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("登录后查看", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool TryParsePublishedDate(string text, out DateTime utc)
        {
            utc = DateTime.MinValue;
            if (String.IsNullOrWhiteSpace(text)) return false;
            string[] formats = { "yyyy-MM-dd", "yyyy/MM/dd", "yyyy.MM.dd" };
            DateTime local;
            if (!DateTime.TryParseExact(text.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out local)) return false;
            try
            {
                utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), ChinaTimeZone());
                return true;
            }
            catch { return false; }
        }

        private sealed class SyncPauseException : Exception
        {
            public SyncPauseException(string message) : base(message) { }
        }
    }
}
