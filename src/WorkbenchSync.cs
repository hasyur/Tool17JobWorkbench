using System;
using System.Collections.Generic;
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
        private bool _browserReady;
        private string _collectorScript;
        private string _expectedNavigationUrl;
        private int _currentHttpDenialCode;
        private string _currentHttpDenialUrl;
        private CancellationTokenSource _syncCancellation;

        private async Task InitializeBrowserAsync()
        {
            try
            {
                string dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tool17JobWorkbench", "BrowserData");
                Directory.CreateDirectory(dataFolder);
                _browser.CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = dataFolder };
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
                SetStatus("内置浏览器初始化失败：" + ex.Message + "。请确认已安装 Microsoft Edge WebView2 Runtime。", false);
            }
        }

        private void Browser_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            Uri uri;
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out uri) || !IsBossHost(uri.Host))
            {
                if (_isSyncing && _syncCancellation != null) _syncCancellation.Cancel();
                e.Cancel = true;
                SetStatus("已拦截非 BOSS 域名的页面跳转", false);
                return;
            }
            if (_isSyncing && _syncCancellation != null && !IsExpectedNavigation(uri.AbsoluteUri, _expectedNavigationUrl) && !IsLoginOrChallengeUrl(uri))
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
                SetStatus("内置浏览器尚未就绪；请稍后重试或检查 WebView2 Runtime。", false);
                return;
            }

            _syncCancellation = new CancellationTokenSource();
            CancellationToken token = _syncCancellation.Token;
            UpdateButtonState(true);
            if (userInitiated) _store.Data.SyncPaused = false;
            DateTime syncStartedUtc = DateTime.UtcNow;
            _store.Data.LastSyncAttemptUtc = syncStartedUtc;
            try { _store.Save(); }
            catch (Exception ex) { SetStatus("无法保存本次尝试时间：" + ex.Message + "；继续本轮更新。", false); }
            UserSettings settings = _store.Data.Settings;
            List<JobRecord> rawBatch = new List<JobRecord>();
            int searchPages = 0;
            int listed = 0;
            int detailRead = 0;
            bool pauseOnBrowser = false;
            try
            {
                for (int i = 0; i < settings.SearchTerms.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    string term = settings.SearchTerms[i];
                    SetStatus("正在搜索 " + (i + 1) + "/" + settings.SearchTerms.Count + "：" + term, false);
                    CollectorResult result = await NavigateAndReadUrlAsync(BuildSearchUrl(settings, term), token);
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
                        continue;
                    }
                    if (result.State != "ok" || result.PageType != "list" || result.Jobs == null || result.Jobs.Count == 0)
                    {
                        pauseOnBrowser = true;
                        throw new SyncPauseException("搜索“" + term + "”没有返回可确认的职位卡片；本轮不写入结果。");
                    }
                    searchPages++;
                    listed += result.Jobs.Count;
                    foreach (CapturedJob capture in result.Jobs)
                    {
                        JobRecord record = CreateRecord(capture, term, syncStartedUtc);
                        if (record != null) rawBatch.Add(record);
                    }
                }

                token.ThrowIfCancellationRequested();
                List<JobRecord> staged = new List<JobRecord>();
                JobRules.MergeBatch(staged, rawBatch, syncStartedUtc, settings);
                Dictionary<string, JobRecord> previouslyStored = new Dictionary<string, JobRecord>(StringComparer.OrdinalIgnoreCase);
                foreach (JobRecord oldJob in _store.Data.Jobs ?? new List<JobRecord>())
                    if (oldJob != null && !previouslyStored.ContainsKey(JobRules.GetStableKey(oldJob)))
                        previouslyStored.Add(JobRules.GetStableKey(oldJob), oldJob);
                List<JobRecord> detailTargets = staged.Where(x => x.Decision != "exclude")
                    .OrderBy(x => GetDetailPriority(x, previouslyStored))
                    .ThenBy(x => QueryOrder(x, settings))
                    .ThenBy(x => x.Title ?? String.Empty, StringComparer.CurrentCultureIgnoreCase)
                    .Take(5).ToList();

                for (int i = 0; i < detailTargets.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    JobRecord candidate = detailTargets[i];
                    if (String.IsNullOrWhiteSpace(candidate.Url) || !IsBossUrl(candidate.Url))
                    {
                        candidate.DetailStatus = "missing";
                        JobRules.Evaluate(candidate, settings);
                        continue;
                    }
                    SetStatus("正在读取详情 " + (i + 1) + "/" + detailTargets.Count + "：" + candidate.Title, false);
                    CollectorResult detail = await NavigateAndReadUrlAsync(candidate.Url, token);
                    if (detail.State == "blocked")
                    {
                        pauseOnBrowser = true;
                        throw new SyncPauseException(detail.Message);
                    }
                    if (detail.State != "ok" || detail.PageType != "detail" || detail.Jobs == null || detail.Jobs.Count != 1)
                    {
                        pauseOnBrowser = true;
                        throw new SyncPauseException("职位详情页无法确认读取；本轮未保存部分结果：" + detail.Message);
                    }
                    CapturedJob details = detail.Jobs[0];
                    if (!String.IsNullOrWhiteSpace(candidate.JobId) && !String.IsNullOrWhiteSpace(details.JobId) &&
                        !String.Equals(candidate.JobId, details.JobId, StringComparison.OrdinalIgnoreCase))
                    {
                        pauseOnBrowser = true;
                        throw new SyncPauseException("详情页职位 ID 与列表卡片不一致；本轮已停止并保留旧结果。");
                    }
                    MergeDetail(candidate, details);
                    candidate.DetailStatus = String.IsNullOrWhiteSpace(details.Description) ? "missing" : "read";
                    JobRules.Evaluate(candidate, settings);
                    detailRead++;
                }

                token.ThrowIfCancellationRequested();
                List<JobRecord> previous = _store.Data.Jobs;
                DateTime? previousSync = _store.Data.LastSyncUtc;
                string previousStatus = _store.Data.LastStatus;
                DateTime? previousStatusAt = _store.Data.LastStatusAtUtc;
                List<JobRecord> working = (previous ?? new List<JobRecord>()).Select(CloneRecord).ToList();
                int addedCount = JobRules.MergeBatch(working, staged, DateTime.UtcNow, settings);
                _store.Data.Jobs = working;
                _store.Data.LastSyncUtc = DateTime.UtcNow;
                _store.Data.SyncPaused = false;
                string done = "更新完成：搜索 " + searchPages + " 个方向，读取 " + listed + " 张职位卡，详情 " + detailRead + " 条；新增 " + addedCount + " 条。页面薪资仅代表招聘信息标注值。";
                _store.Data.LastStatus = done;
                _store.Data.LastStatusAtUtc = DateTime.UtcNow;
                try { _store.Save(); }
                catch
                {
                    _store.Data.Jobs = previous;
                    _store.Data.LastSyncUtc = previousSync;
                    _store.Data.LastStatus = previousStatus;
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
            if (_isSyncing || _store == null || _store.Data == null || _store.Data.Settings == null || _store.Data.SyncPaused) return;
            if (!_store.Data.Settings.AutoSync || !_store.Data.LastSyncUtc.HasValue) return;
            DateTime scheduleBase = _store.Data.LastSyncAttemptUtc.HasValue && _store.Data.LastSyncAttemptUtc.Value > _store.Data.LastSyncUtc.Value
                ? _store.Data.LastSyncAttemptUtc.Value : _store.Data.LastSyncUtc.Value;
            DateTime due = scheduleBase.AddHours(_store.Data.Settings.SyncIntervalHours);
            if (DateTime.UtcNow >= due)
            {
                Task ignored = StartSyncAsync(false);
            }
        }

        private async Task<CollectorResult> NavigateAndReadUrlAsync(string url, CancellationToken token)
        {
            _expectedNavigationUrl = url;
            _currentHttpDenialCode = 0;
            _currentHttpDenialUrl = String.Empty;
            Task navigation = WaitForNavigationAsync(token);
            _browser.CoreWebView2.Navigate(url);
            await navigation;
            ThrowIfExplicitHttpDenial();
            await Task.Delay(1800, token);
            ThrowIfExplicitHttpDenial();
            CollectorResult result = await ReadCurrentPageAsync();
            if (result.State == "loading" || result.State == "unsupported")
            {
                await Task.Delay(2200, token);
                result = await ReadCurrentPageAsync();
            }
            return result;
        }

        private async Task WaitForNavigationAsync(CancellationToken token)
        {
            TaskCompletionSource<bool> completion = new TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = delegate(object sender, CoreWebView2NavigationCompletedEventArgs args)
            {
                completion.TrySetResult(args.IsSuccess);
            };
            _browser.CoreWebView2.NavigationCompleted += handler;
            try
            {
                Task timeout = Task.Delay(TimeSpan.FromSeconds(45), token);
                Task finished = await Task.WhenAny(completion.Task, timeout);
                token.ThrowIfCancellationRequested();
                if (finished != completion.Task) throw new TimeoutException("等待 BOSS 网页加载超过 45 秒");
                bool success = await completion.Task;
                if (!success)
                {
                    ThrowIfExplicitHttpDenial();
                    throw new IOException("BOSS 网页导航失败；请检查网络后重试");
                }
            }
            finally
            {
                _browser.CoreWebView2.NavigationCompleted -= handler;
            }
        }

        private async Task<CollectorResult> ReadCurrentPageAsync()
        {
            string json = await _browser.CoreWebView2.ExecuteScriptAsync(_collectorScript);
            if (String.IsNullOrWhiteSpace(json) || json == "null")
                throw new InvalidDataException("页面采集脚本没有返回结果");
            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(CollectorResult));
            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                CollectorResult result = serializer.ReadObject(stream) as CollectorResult;
                if (result == null || String.IsNullOrWhiteSpace(result.State)) throw new InvalidDataException("无法读取页面采集状态");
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
            DateTime published;
            if (TryParsePublishedDate(record.PublishDateText, out published)) record.PublishedDateUtc = published;
            record.FirstObservedUtc = observedUtc;
            record.LastSeenUtc = observedUtc;
            record.DetailStatus = "preview";
            return record;
        }

        private void MergeDetail(JobRecord target, CapturedJob detail)
        {
            if (!String.IsNullOrWhiteSpace(detail.Title)) target.Title = CleanField(detail.Title);
            if (!String.IsNullOrWhiteSpace(detail.Company)) target.Company = CleanField(detail.Company);
            string detailSalary = CleanSalary(detail.SalaryText);
            if (!String.IsNullOrWhiteSpace(detailSalary) && !IsSalaryPlaceholder(detailSalary))
            {
                target.DetailSalaryText = detailSalary;
                target.SalaryText = !String.IsNullOrWhiteSpace(target.ListingSalaryText) ? target.ListingSalaryText : detailSalary;
            }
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
                DetailSalaryText = source.DetailSalaryText
            };
        }

        private static string BuildSearchUrl(UserSettings settings, string term)
        {
            return "https://www.zhipin.com/web/geek/jobs?city=" + Uri.EscapeDataString(settings.CityCode) + "&query=" + Uri.EscapeDataString(term);
        }

        private static bool IsBossUrl(string url)
        {
            Uri uri;
            return Uri.TryCreate(url, UriKind.Absolute, out uri) && IsBossHost(uri.Host);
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
                throw new SyncPauseException("BOSS 页面返回 HTTP " + _currentHttpDenialCode + "（" + _currentHttpDenialUrl + "）；已暂停自动更新，请在网页中确认账号/访问状态后手动重试。");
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
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || !IsBossHost(uri.Host)) return String.Empty;
            return uri.AbsoluteUri;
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

        private static int QueryOrder(JobRecord job, UserSettings settings)
        {
            string query = (job.SearchTerms ?? new List<string>()).FirstOrDefault();
            int index = settings.SearchTerms.FindIndex(x => String.Equals(x, query, StringComparison.OrdinalIgnoreCase));
            return index < 0 ? Int32.MaxValue : index;
        }

        private static int GetDetailPriority(JobRecord candidate, Dictionary<string, JobRecord> previouslyStored)
        {
            JobRecord prior;
            if (!previouslyStored.TryGetValue(JobRules.GetStableKey(candidate), out prior)) return 0;
            bool changed = Changed(candidate.Title, prior.Title) || Changed(candidate.Company, prior.Company) ||
                           Changed(candidate.SalaryText, prior.SalaryText) || Changed(candidate.LocationText, prior.LocationText) ||
                           Changed(candidate.City, prior.City);
            if (changed) return 1;
            if (!"read".Equals(prior.DetailStatus, StringComparison.OrdinalIgnoreCase) || String.IsNullOrWhiteSpace(prior.Description)) return 2;
            return 3;
        }

        private static bool Changed(string incoming, string previous)
        {
            if (String.IsNullOrWhiteSpace(incoming)) return false;
            return !String.Equals(CleanField(incoming), CleanField(previous), StringComparison.OrdinalIgnoreCase);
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
