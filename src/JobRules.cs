using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Tool17
{
    public static class JobRules
    {
        public const string DetailPageNotFound = "not_found";
        public static readonly IReadOnlyList<string> ExperienceOptions = Array.AsReadOnly(new[]
        {
            "经验不限", "在校/应届", "1年以内", "1-3年", "3-5年", "5-10年", "10年以上"
        });

        private static readonly Regex SalaryRange = new Regex("(?<!\\d)(\\d+(?:\\.\\d+)?)\\s*(K|千|万|W|w|元)?\\s*[-~至到]\\s*(\\d+(?:\\.\\d+)?)\\s*(K|千|万|W|w|元)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex NumericSalary = new Regex("(?<!\\d)(\\d{4,6})\\s*元?", RegexOptions.CultureInvariant);
        private static readonly Regex SingleRate = new Regex("(?<!\\d)(\\d+(?:\\.\\d+)?)\\s*(K|千|万|W|w|元)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex HourlyPay = new Regex("[/／]\\s*(?:小时|时)|时薪|按小时|每小时");
        private static readonly Regex DailyPay = new Regex("[/／]\\s*[天日]|日薪|按天|按日|每天|每日");
        private const int WorkdaysPerMonth = 6 * 52 / 12;
        private const int WorkHoursPerMonth = WorkdaysPerMonth * 8;
        private static readonly Regex FixedPay = new Regex("(?:无责底薪|底薪|固定薪资|固定工资|保底薪资|保底工资)[^\\d]{0,12}(\\d+(?:\\.\\d+)?)\\s*(K|千|万|W|w|元)?(?:\\s*[/／]\\s*(?:小时|时|天|日))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex BossSalaryDigits = new Regex("[\uE031-\uE03A]");
        private static readonly Regex PrivateUseCharacters = new Regex("[\uE000-\uF8FF]");
        private static readonly Regex CityLabel = new Regex(@"^[\p{IsCJKUnifiedIdeographs}]{2,12}$");
        private static readonly TimeZoneInfo ChinaTimeZone = GetChinaTimeZone();

        public static void Evaluate(JobRecord job, UserSettings settings)
        {
            NormalizeStoredSalary(job);
            if (job.Evidence == null) job.Evidence = new List<string>();
            job.Evidence.Clear();
            job.SalaryMinK = null;
            job.SalaryMaxK = null;

            if (String.IsNullOrWhiteSpace(job.Title)) job.Evidence.Add("职位标题未读取到");
            if (String.IsNullOrWhiteSpace(job.Company)) job.Evidence.Add("公司名称未读取到");

            if ("offline".Equals(job.Availability, StringComparison.OrdinalIgnoreCase))
            {
                job.Decision = "exclude";
                job.Evidence.Add("招聘状态：已下线（BOSS 页面明确提示职位已停止招聘）");
                return;
            }

            if (IsDetailPageMissing(job)) job.Evidence.Add("BOSS 职位详情页不存在，需重新核验链接");

            if (IsCompanyBlocked(job.Company, settings == null ? null : settings.BlockedCompanies))
            {
                job.Decision = "exclude";
                job.Evidence.Add("公司已在屏蔽名单：" + (job.Company ?? String.Empty));
                return;
            }

            string title = job.Title ?? String.Empty;
            string excludedTitleTerm = FindMatchingKeyword(title, settings == null ? null : settings.ExcludedTitleTerms);
            if (excludedTitleTerm != null)
            {
                Exclude(job, "职位标题命中排除词", "“" + excludedTitleTerm + "”");
                return;
            }

            string allText = String.Join(" ", new[] { title, job.Company, job.SalaryText, job.City, job.LocationText, job.Description }.Where(x => !String.IsNullOrWhiteSpace(x)));
            string detail = job.Description ?? String.Empty;
            string trainingEvidence = FindTrainingLeadEvidence(allText);
            if (trainingEvidence != null)
            {
                Exclude(job, "培训引流/招生销售", trainingEvidence);
                return;
            }

            Match dispatch = Regex.Match(allText, "劳务派遣|人事派遣", RegexOptions.IgnoreCase);
            if (dispatch.Success && !IsNegated(allText, dispatch.Index))
            {
                Exclude(job, "明确标注劳务派遣", ExtractContext(allText, dispatch.Value));
                return;
            }

            string salesMismatch = FindSalesRoleConflict(title, detail);
            if (salesMismatch == null) salesMismatch = FindOperationalSalesMismatch(title, detail);
            if (salesMismatch != null)
            {
                Exclude(job, "职位标题与实际职责明显不符", salesMismatch);
                return;
            }

            bool hasFullDescription = "read".Equals(job.DetailStatus, StringComparison.OrdinalIgnoreCase) && !String.IsNullOrWhiteSpace(detail);
            List<string> descriptionKeywords = settings == null ? null : settings.DescriptionKeywords;
            if (hasFullDescription && descriptionKeywords != null && descriptionKeywords.Count > 0)
            {
                string matchedKeyword = FindMatchingKeyword(detail, descriptionKeywords);
                if (matchedKeyword == null)
                {
                    Exclude(job, "JD 正文未命中任何关键词", String.Empty);
                    return;
                }
                job.Evidence.Add("JD 关键词命中：" + matchedKeyword);
            }

            bool relevant = HasAiEvidence(title, detail, settings == null ? null : settings.SearchTerms);
            bool needsReview = IsDetailPageMissing(job);
            if (!relevant)
            {
                if (hasFullDescription)
                {
                    Exclude(job, "完整职位详情未发现 Agent/AI 应用开发职责证据", "职位详情正文未找到 Agent、智能体、大模型或 AI 应用开发相关内容");
                    return;
                }
                needsReview = true;
                job.Evidence.Add("列表卡片未展示 Agent/AI 应用职责；详情尚未核验，暂不据此排除");
            }

            if (relevant && !HasApplicationDuties(title, detail, settings == null ? null : settings.SearchTerms))
            {
                needsReview = true;
                job.Evidence.Add("目前只有 AI/Agent 标签或泛化提及，详情没有明确展示应用开发、模型集成、RAG、工作流或智能体职责");
            }
            if (String.IsNullOrWhiteSpace(job.SalaryText) || IsSalaryPlaceholder(job.SalaryText))
            {
                needsReview = true;
                job.Evidence.Add("薪资未显示，不能判断是否落在目标范围内");
            }
            else
            {
                double min;
                double max;
                if (!TryParseMonthlySalaryK(job.SalaryText, out min, out max))
                {
                    needsReview = true;
                    job.Evidence.Add("薪资格式无法可靠解析：" + job.SalaryText);
                }
                else
                {
                    job.SalaryMinK = (int)Math.Round(min, MidpointRounding.AwayFromZero);
                    job.SalaryMaxK = (int)Math.Round(max, MidpointRounding.AwayFromZero);
                    int targetMin = settings == null ? 8 : settings.SalaryMinK;
                    int targetMax = settings == null ? 12 : settings.SalaryMaxK;
                    string comparedPay = FormatSalaryForComparison(job.SalaryText, min, max);
                    if (max < targetMin || min > targetMax)
                    {
                        Exclude(job, "薪资范围与目标不重叠", "页面标注 " + comparedPay + "，目标为 " + targetMin + "–" + targetMax + "K/月");
                        return;
                    }
                    job.Evidence.Add("页面标注薪资：" + comparedPay + "（按范围重叠匹配目标）");

                    double detailMinimum;
                    double detailMaximum;
                    if ((!job.DetailHadCurrentListing.HasValue || job.DetailHadCurrentListing.Value) &&
                        (!job.DetailHadCurrentListing.HasValue || String.Equals(job.ListingSalaryText ?? String.Empty, job.ListingSalaryAtDetailCheck ?? String.Empty, StringComparison.OrdinalIgnoreCase)) &&
                        !String.IsNullOrWhiteSpace(job.ListingSalaryText) && !String.IsNullOrWhiteSpace(job.DetailSalaryText) &&
                        TryParseMonthlySalaryK(job.ListingSalaryText, out min, out max) &&
                        TryParseMonthlySalaryK(job.DetailSalaryText, out detailMinimum, out detailMaximum) &&
                        (Math.Abs(min - detailMinimum) > 0.01 || Math.Abs(max - detailMaximum) > 0.01))
                    {
                        needsReview = true;
                        job.Evidence.Add("页面薪资前后不一致：职位卡写“" + job.ListingSalaryText + "”，详情页写“" + job.DetailSalaryText + "”");
                    }

                    Match fixedPay = FixedPay.Match(detail);
                    if (fixedPay.Success)
                    {
                        int fixedPeriods = GetMonthlyPayPeriods(fixedPay.Value);
                        string fixedUnit = fixedPay.Groups[2].Success || fixedPeriods == 1 ? fixedPay.Groups[2].Value : "元";
                        double fixedK = ConvertPayToK(fixedPay.Groups[1].Value, fixedUnit) * fixedPeriods;
                        if (fixedK < targetMin && max >= targetMin)
                        {
                            needsReview = true;
                            job.Evidence.Add("薪资口径待核实：职位卡写 " + job.SalaryText + "，职责说明写“" + ExtractContext(detail, fixedPay.Value) + "”");
                        }
                    }
                }
            }

            string targetCity = settings == null ? null : settings.City;
            targetCity = NormalizeCityName(String.IsNullOrWhiteSpace(targetCity) ? "厦门" : targetCity);
            string city = ReadCityLabel(job.ListingCityText);
            // Older records can have the complete detail address copied into City.
            if (city.Length == 0 && !String.Equals(job.City, job.LocationText, StringComparison.OrdinalIgnoreCase))
                city = ReadCityLabel(job.City);
            string location = new[] { job.LocationText, job.City, job.ListingLocationText, job.ListingCityText }
                .FirstOrDefault(text => !String.IsNullOrWhiteSpace(text)) ?? String.Empty;
            location = location.Trim();
            bool outsideTargetCity = city.Length > 0 && !String.Equals(city, targetCity, StringComparison.OrdinalIgnoreCase);
            if (outsideTargetCity || !location.StartsWith(targetCity, StringComparison.OrdinalIgnoreCase))
            {
                string remoteLocation = ContainsAny(location, "远程", "居家办公") ? location : job.ListingLocationText;
                if (ContainsAny(remoteLocation, "远程", "居家办公"))
                {
                    needsReview = true;
                    job.Evidence.Add("地点注明远程，需确认是否适合在" + targetCity + "工作：" + remoteLocation);
                }
                else if (outsideTargetCity)
                {
                    Exclude(job, "工作地点不在目标城市", "职位地点为" + city + "，目标城市为" + targetCity);
                    return;
                }
                else
                {
                    needsReview = true;
                    job.Evidence.Add(location.Length == 0 ? "工作地点未读取到" : "地点信息不足，无法确认是否在目标城市：" + location);
                }
            }

            List<string> experienceFilters = settings == null ? null : settings.ExperienceFilters;
            if (experienceFilters != null && experienceFilters.Count > 0)
            {
                string experience = NormalizeExperience(job.Experience);
                if (!ExperienceOptions.Contains(experience))
                {
                    needsReview = true;
                    job.Evidence.Add(String.IsNullOrWhiteSpace(job.Experience)
                        ? "未读取到工作经验要求，需核实"
                        : "工作经验要求无法归类，需核实：" + job.Experience);
                }
                else if (!experienceFilters.Contains(experience))
                {
                    Exclude(job, "工作经验不符合所选条件",
                        "页面要求 " + job.Experience + "，已选 " + String.Join("、", experienceFilters));
                    return;
                }
                else
                {
                    job.Evidence.Add("工作经验符合所选条件：" + job.Experience);
                }
            }

            if (ContainsAny(allText, "劳务外包", "第三方签约", "外包驻场"))
            {
                needsReview = true;
                job.Evidence.Add("用工关系需核实：" + ExtractContext(allText, FindFirst(allText, "劳务外包", "第三方签约", "外包驻场")));
            }

            if (!"read".Equals(job.DetailStatus, StringComparison.OrdinalIgnoreCase) && !"inline".Equals(job.DetailStatus, StringComparison.OrdinalIgnoreCase))
            {
                needsReview = true;
                job.Evidence.Add("尚未读取到职位详情；当前仅按列表卡片预筛");
            }
            else if (String.IsNullOrWhiteSpace(detail))
            {
                needsReview = true;
                job.Evidence.Add("职位详情正文为空，无法核验职责和用工方式");
            }

            if (!String.IsNullOrWhiteSpace(job.PublishDateText) && job.PublishedDateUtc == null)
                job.Evidence.Add("网站日期文字：“" + job.PublishDateText + "”；未提供可核实的具体发布日期");

            job.Decision = needsReview ? "review" : "recommend";
            if (!needsReview) job.Evidence.Add("城市、薪资范围、相关职责和详情均有页面证据");
        }

        private static string NormalizeExperience(string text)
        {
            string experience = Regex.Replace(text ?? String.Empty, @"\s+", String.Empty).Replace('／', '/');
            switch (experience)
            {
                case "工作经验不限":
                case "无需经验":
                case "无需工作经验":
                case "无经验要求":
                    return "经验不限";
                case "应届":
                case "应届生":
                case "应届毕业生":
                case "在校":
                case "在校生":
                    return "在校/应届";
                case "1年以下":
                    return "1年以内";
                case "10年及以上":
                case "10年+":
                    return "10年以上";
                default:
                    return Regex.Replace(experience, "[－–—~～至到]", "-");
            }
        }

        public static string FindTrainingLeadEvidence(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            string[] direct = { "培训贷", "先学后付", "先培训后就业", "培训费由学员承担", "入职需缴培训费", "报名缴费" };
            foreach (string term in direct)
            {
                int index = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                if (index >= 0 && !IsNegated(text, index)) return ExtractContext(text, term);
            }
            if (ContainsAny(text, "课程顾问", "招生顾问", "招生老师", "学员邀约", "课程销售", "培训引流", "教育咨询") &&
                ContainsAny(text, "引流", "招生", "报名", "学员", "课程销售", "电话邀约", "电话销售"))
            {
                string role = FindFirst(text, "课程顾问", "招生顾问", "招生老师", "学员邀约", "课程销售", "培训引流", "教育咨询");
                if (role != null && IsAssignedRole(text, role)) return ExtractContext(text, role);
            }
            return null;
        }

        public static string FindSalesRoleConflict(string title, string description)
        {
            string role = FindFirst(description, "抖音运营专员", "电话销售", "电销专员", "销售顾问", "课程顾问", "招商专员", "商务拓展专员", "客服销售");
            if (role != null && IsAssignedRole(description, role) && (ContainsAny(title, "AI", "人工智能", "Agent", "智能体", "算法", "研发", "开发", "工程师")))
                return "标题“" + title + "”与职责中的“" + role + "”冲突；正文：“" + ExtractContext(description, role) + "”";
            if (role != null && IsAssignedRole(description, role) && ContainsAny(title, "运营", "AI", "智能体", "开发", "工程师") && ContainsAny(description, "销售", "提成", "客户开发", "拉新"))
                return "标题“" + title + "”与销售职责“" + ExtractContext(description, role) + "”冲突";
            return null;
        }

        public static string FindOperationalSalesMismatch(string title, string description)
        {
            if (!ContainsAny(title, "运营专员", "运营岗", "运营人员", "运营")) return null;
            if (IsSalesSupportToolDescription(description)) return null;
            string[] salesActions = { "陌拜", "拓客", "电话邀约", "电话销售", "签单", "销售业绩", "销售指标", "客户开发", "销售提成", "销售转化", "成交" };
            int actionCount = salesActions.Count(x => !String.IsNullOrEmpty(description) && description.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
            bool explicitResponsibility = ContainsAny(description, "负责", "岗位职责", "工作职责", "工作内容", "主要职责");
            if (actionCount >= 2 && (explicitResponsibility || actionCount >= 3))
            {
                string action = FindFirst(description, salesActions);
                return "职位标题“" + title + "”带运营职责，但正文集中描述销售拓客/签单工作：“" + ExtractContext(description, action) + "”";
            }
            return null;
        }

        public static bool TryParseMonthlySalaryK(string text, out double minimum, out double maximum)
        {
            minimum = 0;
            maximum = 0;
            if (String.IsNullOrWhiteSpace(text)) return false;
            text = NormalizeSalaryText(text);
            if (PrivateUseCharacters.IsMatch(text) || (HourlyPay.IsMatch(text) && DailyPay.IsMatch(text))) return false;
            int monthlyPeriods = GetMonthlyPayPeriods(text);
            Match match = SalaryRange.Match(text);
            if (match.Success)
            {
                string unit1 = match.Groups[2].Value;
                string unit2 = match.Groups[4].Value;
                if (unit1.Length == 0) unit1 = unit2;
                if (unit2.Length == 0) unit2 = unit1;
                if (monthlyPeriods != 1 && unit1.Length == 0) unit1 = unit2 = "元";
                minimum = Math.Round(ConvertPayToK(match.Groups[1].Value, unit1) * monthlyPeriods, 8);
                maximum = Math.Round(ConvertPayToK(match.Groups[3].Value, unit2) * monthlyPeriods, 8);
                return minimum > 0 && maximum >= minimum;
            }
            if (monthlyPeriods != 1)
            {
                Match rate = SingleRate.Match(text);
                if (!rate.Success) return false;
                string unit = rate.Groups[2].Success ? rate.Groups[2].Value : "元";
                minimum = maximum = Math.Round(ConvertPayToK(rate.Groups[1].Value, unit) * monthlyPeriods, 8);
                return minimum > 0;
            }
            Match numeric = NumericSalary.Match(text);
            if (numeric.Success)
            {
                double amount;
                if (Double.TryParse(numeric.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out amount))
                {
                    minimum = amount / 1000.0;
                    maximum = minimum;
                    return true;
                }
            }
            return false;
        }

        public static string NormalizeSalaryText(string text)
        {
            if (String.IsNullOrEmpty(text)) return text;
            // BOSS salary cards use U+E031 through U+E03A to display 0 through 9.
            return BossSalaryDigits.Replace(text, match => ((char)('0' + match.Value[0] - '\uE031')).ToString());
        }

        public static bool NormalizeStoredSalary(JobRecord job)
        {
            string salary = NormalizeSalaryText(job.SalaryText);
            string listing = NormalizeSalaryText(job.ListingSalaryText);
            string detail = NormalizeSalaryText(job.DetailSalaryText);
            if (salary == job.SalaryText && listing == job.ListingSalaryText && detail == job.DetailSalaryText)
                return false;

            job.SalaryText = salary;
            job.ListingSalaryText = listing;
            job.DetailSalaryText = detail;
            return true;
        }

        public static string FormatSalaryForComparison(string text)
        {
            double min;
            double max;
            return TryParseMonthlySalaryK(text, out min, out max) ? FormatSalaryForComparison(text, min, max) : text;
        }

        private static string FormatSalaryForComparison(string text, double min, double max)
        {
            int periods = GetMonthlyPayPeriods(text);
            if (periods == 1) return text;
            string range = min.ToString("0.###", CultureInfo.InvariantCulture);
            if (max != min) range += "–" + max.ToString("0.###", CultureInfo.InvariantCulture);
            return text + "，折合约 " + range + "K/月";
        }

        private static int GetMonthlyPayPeriods(string text)
        {
            if (HourlyPay.IsMatch(text)) return WorkHoursPerMonth;
            if (DailyPay.IsMatch(text)) return WorkdaysPerMonth;
            return 1;
        }

        public static bool IsSalaryPlaceholder(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return true;
            string value = text.Trim();
            return value == "元" || value == "K" || value == "登录查看" || value == "登录后查看";
        }

        public static string GetStableKey(JobRecord job)
        {
            if (!String.IsNullOrWhiteSpace(job.JobId)) return "id:" + job.JobId.Trim().ToLowerInvariant();
            string id = ExtractJobId(job.Url);
            if (!String.IsNullOrWhiteSpace(id)) return "id:" + id.ToLowerInvariant();
            string company = NormalizeIdentity(job.Company);
            string title = NormalizeIdentity(job.Title);
            string city = NormalizeIdentity(String.IsNullOrWhiteSpace(job.City) ? job.LocationText : job.City);
            if (company.Length > 0 && title.Length > 0 && city.Length > 0)
                return "near:" + company + "|" + title + "|" + city;
            return "url:" + NormalizeUrl(job.Url);
        }

        public static string GetNearDuplicateKey(JobRecord job)
        {
            if (job == null) return String.Empty;
            string company = NormalizeIdentity(job.Company);
            string title = NormalizeIdentity(job.Title);
            string city = NormalizeIdentity(String.IsNullOrWhiteSpace(job.City) ? job.LocationText : job.City);
            if (company.Length == 0 || title.Length == 0 || city.Length == 0) return String.Empty;
            return company + "|" + title + "|" + city;
        }

        public static int MergeBatch(List<JobRecord> existing, List<JobRecord> batch, DateTime observedUtc, UserSettings settings)
        {
            if (existing == null) throw new ArgumentNullException("existing");
            Dictionary<string, JobRecord> byKey = new Dictionary<string, JobRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (JobRecord oldJob in existing)
            {
                if (oldJob == null) continue;
                if (oldJob.SourceUrls == null) oldJob.SourceUrls = new List<string>();
                if (oldJob.SearchTerms == null) oldJob.SearchTerms = new List<string>();
                if (oldJob.Evidence == null) oldJob.Evidence = new List<string>();
                oldJob.StableKey = GetStableKey(oldJob);
                if (!byKey.ContainsKey(oldJob.StableKey)) byKey.Add(oldJob.StableKey, oldJob);
            }
            int added = 0;
            foreach (JobRecord incoming in batch ?? new List<JobRecord>())
            {
                if (incoming == null) continue;
                string key = GetStableKey(incoming);
                JobRecord current;
                if (byKey.TryGetValue(key, out current))
                {
                    MergeFields(current, incoming);
                    current.LastSeenUtc = observedUtc;
                    if (!String.IsNullOrWhiteSpace(incoming.Url) && !current.SourceUrls.Any(x => String.Equals(x, incoming.Url, StringComparison.OrdinalIgnoreCase)))
                        current.SourceUrls.Add(incoming.Url);
                    AddDistinct(current.SourceUrls, incoming.SourceUrls);
                    AddDistinct(current.SearchTerms, incoming.SearchTerms);
                    if (!String.IsNullOrWhiteSpace(incoming.Url) &&
                        (incoming.ListingObservedThisSync || String.IsNullOrWhiteSpace(current.Url))) current.Url = incoming.Url;
                }
                else
                {
                    incoming.StableKey = key;
                    if (incoming.FirstObservedUtc == DateTime.MinValue) incoming.FirstObservedUtc = observedUtc;
                    incoming.LastSeenUtc = observedUtc;
                    if (incoming.SourceUrls == null) incoming.SourceUrls = new List<string>();
                    if (incoming.SearchTerms == null) incoming.SearchTerms = new List<string>();
                    if (incoming.Evidence == null) incoming.Evidence = new List<string>();
                    if (incoming.Url != null && !incoming.SourceUrls.Contains(incoming.Url)) incoming.SourceUrls.Add(incoming.Url);
                    existing.Add(incoming);
                    byKey.Add(key, incoming);
                    current = incoming;
                    added++;
                }
                Evaluate(current, settings);
            }
            return added;
        }

        public static List<JobRecord> SelectDetailTargets(List<JobRecord> listedJobs, List<JobRecord> storedJobs, DateTime nowUtc, UserSettings settings, bool recheckUnlistedReviews = false)
        {
            List<JobRecord> listed = (listedJobs ?? new List<JobRecord>()).Where(x => x != null).ToList();
            List<JobRecord> stored = (storedJobs ?? new List<JobRecord>()).Where(x => x != null).ToList();
            Dictionary<string, JobRecord> storedByKey = new Dictionary<string, JobRecord>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, JobRecord> listedByKey = new Dictionary<string, JobRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (JobRecord job in stored)
                if (!storedByKey.ContainsKey(GetStableKey(job))) storedByKey.Add(GetStableKey(job), job);
            foreach (JobRecord job in listed)
                if (!listedByKey.ContainsKey(GetStableKey(job))) listedByKey.Add(GetStableKey(job), job);

            List<JobRecord> targets = new List<JobRecord>();
            HashSet<string> selectedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            DateTime recommendationDue = nowUtc.AddDays(-3);
            foreach (JobRecord previous in storedByKey.Values
                .Where(IsUnprocessedRecommendation)
                .Where(job => !job.LastDetailCheckedUtc.HasValue || job.LastDetailCheckedUtc.Value < recommendationDue)
                .OrderBy(job => job.LastDetailCheckedUtc ?? DateTime.MinValue)
                .ThenBy(job => job.FirstObservedUtc)
                .ThenBy(job => job.Title ?? String.Empty, StringComparer.CurrentCultureIgnoreCase))
            {
                JobRecord current;
                JobRecord candidate = listedByKey.TryGetValue(GetStableKey(previous), out current) ? current : previous;
                if (IsOldDetailCandidate(candidate, settings)) AddDetailTarget(targets, selectedKeys, candidate);
            }

            foreach (JobRecord job in listed.OrderBy(x => x.FirstObservedUtc).ThenBy(x => x.Title ?? String.Empty, StringComparer.CurrentCultureIgnoreCase))
            {
                if (!storedByKey.ContainsKey(GetStableKey(job)) && IsNewDetailCandidate(job, settings))
                    AddDetailTarget(targets, selectedKeys, job);
            }

            foreach (JobRecord job in listed)
            {
                JobRecord previous;
                if (!storedByKey.TryGetValue(GetStableKey(job), out previous) || !IsNewDetailCandidate(job, settings)) continue;
                if (!IsVerifiedDetail(previous) || IsDetailPageMissing(previous)) AddDetailTarget(targets, selectedKeys, job);
            }
            foreach (JobRecord job in stored)
            {
                JobRecord current;
                if (listedByKey.TryGetValue(GetStableKey(job), out current) || !IsNewDetailCandidate(job, settings)) continue;
                if (!IsVerifiedDetail(job)) AddDetailTarget(targets, selectedKeys, job);
            }

            foreach (JobRecord job in listed)
            {
                JobRecord previous;
                if (!storedByKey.TryGetValue(GetStableKey(job), out previous) || !IsOldDetailCandidate(job, settings)) continue;
                if (HasCardInfoChanged(job, previous)) AddDetailTarget(targets, selectedKeys, job);
            }

            if (recheckUnlistedReviews)
            {
                foreach (JobRecord job in storedByKey.Values)
                {
                    if ((job.Decision ?? "review") != "review" || (job.Disposition ?? "none") != "none") continue;
                    if (listedByKey.ContainsKey(GetStableKey(job)) || !IsOldDetailCandidate(job, settings)) continue;
                    AddDetailTarget(targets, selectedKeys, job);
                }
            }

            return targets;
        }

        public static DateTime? GetEffectiveDetailCheckUtc(JobRecord job)
        {
            if (job == null) return null;
            return job.LastDetailCheckedUtc;
        }

        public static bool IsUnprocessedRecommendation(JobRecord job)
        {
            return job.Decision == "recommend" && (job.Disposition ?? "none") == "none";
        }

        public static bool IsDetailPageMissing(JobRecord job)
        {
            return DetailPageNotFound.Equals(job.LastDetailAvailability, StringComparison.OrdinalIgnoreCase);
        }

        public static void RecordMissingDetailPage(JobRecord job, DateTime checkedUtc)
        {
            job.LastDetailAvailability = DetailPageNotFound;
            job.LastDetailCheckedUtc = checkedUtc;
        }

        public static bool HasCardInfoChanged(JobRecord incoming, JobRecord previous)
        {
            if (incoming == null || previous == null) return false;
            return ChangedCardField(incoming.ListingTitleText, previous.ListingTitleText) ||
                   ChangedCompany(incoming.ListingCompanyText, previous.ListingCompanyText) ||
                   ChangedSalary(incoming.ListingSalaryText, String.IsNullOrWhiteSpace(previous.ListingSalaryText) ? previous.SalaryText : previous.ListingSalaryText) ||
                   ChangedCompany(incoming.ListingCityText, previous.ListingCityText) ||
                   ChangedCompany(incoming.ListingLocationText, previous.ListingLocationText) ||
                   ChangedCompany(incoming.ListingExperienceText, previous.ListingExperienceText) ||
                   ChangedCompany(incoming.ListingEducationText, previous.ListingEducationText) ||
                   ChangedCompany(incoming.ListingSummaryText, previous.ListingSummaryText) ||
                   ChangedCompany(incoming.ListingPublishDateText, previous.ListingPublishDateText) ||
                   (previous.LastDetailCheckedUtc.HasValue && previous.DetailHadCurrentListing.HasValue && !previous.DetailHadCurrentListing.Value &&
                    !String.IsNullOrWhiteSpace(previous.DetailSalaryText) && ChangedSalary(incoming.ListingSalaryText, previous.DetailSalaryText)) ||
                   ("offline".Equals(previous.Availability, StringComparison.OrdinalIgnoreCase) &&
                    "active".Equals(incoming.Availability, StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsCompanyBlocked(string company, IEnumerable<string> blockedCompanies)
        {
            string normalized = NormalizeCompanyName(company);
            if (normalized.Length == 0) return false;
            return (blockedCompanies ?? Enumerable.Empty<string>())
                .Any(x => NormalizeCompanyName(x) == normalized);
        }

        public static List<string> CleanBlockedCompanies(IEnumerable<string> blockedCompanies)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string item in blockedCompanies ?? Enumerable.Empty<string>())
            {
                string value = Regex.Replace((item ?? String.Empty).Trim(), "\\s+", " ");
                string normalized = NormalizeCompanyName(value);
                if (normalized.Length == 0 || !seen.Add(normalized)) continue;
                result.Add(value);
            }
            return result;
        }

        public static string NormalizeCompanyName(string company)
        {
            return Regex.Replace((company ?? String.Empty).ToUpperInvariant(), "[\\p{Z}\\s]", String.Empty);
        }

        public static List<string> CleanKeywordTerms(IEnumerable<string> terms)
        {
            return (terms ?? Enumerable.Empty<string>())
                .Where(term => !String.IsNullOrWhiteSpace(term))
                .Select(term => term.Trim())
                .GroupBy(NormalizeKeywordText, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
        }

        private static string FindMatchingKeyword(string text, List<string> terms)
        {
            if (terms == null || terms.Count == 0 || String.IsNullOrWhiteSpace(text)) return null;
            string normalizedText = NormalizeKeywordText(text);
            foreach (string term in terms)
            {
                if (String.IsNullOrWhiteSpace(term)) continue;
                string normalizedTerm = NormalizeKeywordText(term);
                if (Regex.IsMatch(normalizedTerm, @"^[A-Za-z0-9]+$"))
                {
                    string pattern = @"(?<![A-Za-z0-9])" + normalizedTerm + @"(?![A-Za-z0-9])";
                    if (Regex.IsMatch(normalizedText, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return term;
                }
                else if (normalizedText.IndexOf(normalizedTerm, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return term;
                }
            }
            return null;
        }

        private static string NormalizeKeywordText(string value)
        {
            string normalized = Regex.Replace(value.Normalize(NormalizationForm.FormKC).Trim(), @"\s+", " ");
            return Regex.Replace(normalized, @"(?<=[\u4e00-\u9fff]) | (?=[\u4e00-\u9fff])", String.Empty);
        }

        public static bool TryValidateNextSearchPage(string currentUrl, string nextUrl, out string validatedUrl)
        {
            validatedUrl = String.Empty;
            Uri current;
            Uri next;
            if (!Uri.TryCreate(currentUrl, UriKind.Absolute, out current) ||
                !Uri.TryCreate(nextUrl, UriKind.Absolute, out next) ||
                !IsHttpScheme(current.Scheme) || !IsHttpScheme(next.Scheme) ||
                !IsBossHost(current.Host) || !IsBossHost(next.Host) ||
                !String.Equals(current.AbsolutePath, next.AbsolutePath, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(current.AbsolutePath, "/web/geek/jobs", StringComparison.OrdinalIgnoreCase))
                return false;
            foreach (string key in new[] { "city", "query" })
            {
                string currentValue = GetQueryValue(current.Query, key);
                string nextValue = GetQueryValue(next.Query, key);
                if (!String.IsNullOrEmpty(currentValue) && !String.Equals(currentValue, nextValue, StringComparison.OrdinalIgnoreCase)) return false;
            }
            validatedUrl = next.AbsoluteUri;
            return true;
        }

        public static bool IsChinaToday(DateTime utc, DateTime nowUtc)
        {
            return GetChinaDate(utc) == GetChinaDate(nowUtc);
        }

        public static DateTime GetChinaDate(DateTime utc)
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), ChinaTimeZone).Date;
        }

        private static TimeZoneInfo GetChinaTimeZone()
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.CreateCustomTimeZone("UTC+08", TimeSpan.FromHours(8), "UTC+08", "UTC+08");
            }
        }

        public static bool MatchesRecruiterActivity(JobRecord job, RecruiterActivityFilter filter, DateTime nowUtc)
        {
            if (filter == RecruiterActivityFilter.Any) return true;
            if (String.IsNullOrWhiteSpace(job.RecruiterActivityText) || !job.RecruiterActivityObservedUtc.HasValue ||
                job.RecruiterActivityObservedUtc.Value > nowUtc) return false;

            int age = (GetChinaDate(nowUtc) - GetChinaDate(job.RecruiterActivityObservedUtc.Value)).Days;
            string label = job.RecruiterActivityText.Replace(" ", String.Empty);
            bool dayOfObservation = label == "刚刚活跃" || label == "今日活跃" || label == "今天活跃" || label == "在线";
            if (filter == RecruiterActivityFilter.Today) return age == 0 && dayOfObservation;

            // Today and yesterday labels identify a calendar date. A BOSS three-day bucket
            // does not say which day it refers to, so it expires at the next China date.
            bool dayBeforeObservation = label == "昨日活跃" || label == "昨天活跃";
            bool threeDayBucket = label == "3日内活跃" || label == "3天内活跃";
            return (dayOfObservation && age <= 2) || (dayBeforeObservation && age <= 1) || (threeDayBucket && age == 0);
        }

        public static void ObserveRecruiterActivity(JobRecord job, string label, DateTime observedUtc)
        {
            if (String.IsNullOrWhiteSpace(label) || observedUtc < job.RecruiterActivityObservedUtc) return;
            job.RecruiterActivityText = label;
            job.RecruiterActivityObservedUtc = observedUtc;
        }

        public static string NormalizeUrl(string url)
        {
            if (String.IsNullOrWhiteSpace(url)) return String.Empty;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return url.Trim().ToLowerInvariant();
            return (uri.Host + uri.AbsolutePath).TrimEnd('/').ToLowerInvariant();
        }

        private static void Exclude(JobRecord job, string reason, string evidence)
        {
            job.Decision = "exclude";
            job.Evidence.Add("排除：" + reason);
            if (!String.IsNullOrWhiteSpace(evidence)) job.Evidence.Add("证据：" + evidence);
        }

        private static bool HasAiEvidence(string title, string description, List<string> configuredTerms)
        {
            string combined = (title ?? String.Empty) + " " + (description ?? String.Empty);
            return ContainsAny(combined, "AI", "人工智能", "Agent", "智能体", "大模型", "LLM", "RAG", "生成式", "模型应用") ||
                   (configuredTerms ?? new List<string>()).Any(term => !String.IsNullOrWhiteSpace(term) && combined.IndexOf(term.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool HasApplicationDuties(string title, string description, List<string> configuredTerms)
        {
            string combined = (title ?? String.Empty) + " " + (description ?? String.Empty);
            bool target = ContainsAny(combined, "Agent", "智能体", "RAG", "知识库问答", "大模型应用", "AI应用", "模型接入", "LLM", "工作流", "智能助手");
            bool action = ContainsAny(description, "开发", "构建", "搭建", "集成", "接入", "编排", "部署", "落地", "实现", "研发", "调用", "设计");
            if (target && action) return true;
            bool explicitUserTerm = false;
            foreach (string term in configuredTerms ?? new List<string>())
                if (!String.IsNullOrWhiteSpace(term) && title.IndexOf(term.Trim(), StringComparison.OrdinalIgnoreCase) >= 0) explicitUserTerm = true;
            return explicitUserTerm && target && action;
        }

        private static bool IsAssignedRole(string text, string role)
        {
            if (String.IsNullOrWhiteSpace(text) || String.IsNullOrWhiteSpace(role)) return false;
            int index = text.IndexOf(role, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return false;
            string before = text.Substring(0, index).Trim();
            if (before.Length == 0) return true;
            if (Regex.IsMatch(before, "(?:岗位职责|工作职责|职位职责|岗位描述|招聘岗位|招聘职位|工作内容)[：:：\\s\\-—]*$", RegexOptions.IgnoreCase)) return true;
            if (Regex.IsMatch(before, "(?:为|面向|服务于|支持|赋能|帮助|给)\\s*$")) return false;
            if (Regex.IsMatch(before, "(?:负责|主要负责|工作是|职责是)[^。；;]{0,12}$")) return true;
            return false;
        }

        private static bool IsSalesSupportToolDescription(string description)
        {
            if (String.IsNullOrWhiteSpace(description)) return false;
            return Regex.IsMatch(description,
                "(?:为|面向|服务于|支持|赋能)[^。；;]{0,16}(?:销售人员|销售团队|销售部门|运营人员)[^。；;]{0,12}(?:开发|构建|设计|打造|研发)[^。；;]{0,12}(?:工具|系统|平台|软件)",
                RegexOptions.IgnoreCase);
        }

        private static bool IsNegated(string text, int index)
        {
            int start = Math.Max(0, index - 10);
            string before = text.Substring(start, index - start);
            return Regex.IsMatch(before, "(?:非|不是|不属于|无需|无须|不涉及|不做|拒绝|免除|不提供|无需承担|不收取|不收|免收|免缴|无需缴纳|不需要缴纳)[^。；;，,]{0,5}$", RegexOptions.IgnoreCase);
        }

        private static string ReadCityLabel(string text)
        {
            string city = NormalizeCityName(text);
            return CityLabel.IsMatch(city) && !ContainsAny(city, "远程", "居家", "全国", "不限", "未知", "未填写", "待定", "未读取")
                ? city : String.Empty;
        }

        private static string NormalizeCityName(string text)
        {
            string city = (text ?? String.Empty).Trim();
            return city.Length > 1 && city.EndsWith("市", StringComparison.Ordinal) ? city.Substring(0, city.Length - 1) : city;
        }

        private static bool ContainsAny(string text, params string[] values)
        {
            if (String.IsNullOrEmpty(text)) return false;
            foreach (string value in values)
                if (!String.IsNullOrEmpty(value) && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static string FindFirst(string text, params string[] values)
        {
            if (String.IsNullOrEmpty(text)) return null;
            foreach (string value in values)
                if (!String.IsNullOrEmpty(value) && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0) return value;
            return null;
        }

        private static string ExtractContext(string text, string token)
        {
            if (String.IsNullOrEmpty(text) || String.IsNullOrEmpty(token)) return text ?? String.Empty;
            int index = text.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return token;
            int start = Math.Max(0, index - 24);
            int length = Math.Min(text.Length - start, token.Length + 60);
            string value = text.Substring(start, length).Trim();
            return value.Length > 120 ? value.Substring(0, 117) + "..." : value;
        }

        private static string NormalizeIdentity(string text)
        {
            return Regex.Replace((text ?? String.Empty).ToLowerInvariant(), "[^\\p{L}\\p{N}]", String.Empty);
        }

        private static bool IsBossHost(string host)
        {
            return String.Equals(host, "zhipin.com", StringComparison.OrdinalIgnoreCase) ||
                   (host ?? String.Empty).EndsWith(".zhipin.com", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsHttpScheme(string scheme)
        {
            return String.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        }

        private static string GetQueryValue(string query, string key)
        {
            foreach (string part in (query ?? String.Empty).TrimStart('?').Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] pieces = part.Split(new[] { '=' }, 2);
                string candidateKey = Uri.UnescapeDataString(pieces[0].Replace('+', ' '));
                if (!String.Equals(candidateKey, key, StringComparison.OrdinalIgnoreCase)) continue;
                return pieces.Length > 1 ? Uri.UnescapeDataString(pieces[1].Replace('+', ' ')) : String.Empty;
            }
            return String.Empty;
        }

        private static void AddDetailTarget(List<JobRecord> targets, HashSet<string> selectedKeys, JobRecord job)
        {
            string key = GetStableKey(job);
            if (selectedKeys.Add(key)) targets.Add(job);
        }

        private static bool IsNewDetailCandidate(JobRecord job, UserSettings settings)
        {
            return !"exclude".Equals(job == null ? null : job.Decision, StringComparison.OrdinalIgnoreCase) && IsOldDetailCandidate(job, settings);
        }

        private static bool IsOldDetailCandidate(JobRecord job, UserSettings settings)
        {
            if (job == null || "offline".Equals(job.Availability, StringComparison.OrdinalIgnoreCase) ||
                IsCompanyBlocked(job.Company, settings == null ? null : settings.BlockedCompanies)) return false;
            Uri uri;
            return Uri.TryCreate(job.Url, UriKind.Absolute, out uri) && IsHttpScheme(uri.Scheme) && IsBossHost(uri.Host) &&
                   uri.AbsolutePath.IndexOf("/job_detail/", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool ChangedCardField(string incoming, string previous)
        {
            if (String.IsNullOrWhiteSpace(incoming) || String.IsNullOrWhiteSpace(previous)) return false;
            string left = Regex.Replace(incoming.Trim(), "\\s+", " ");
            string right = Regex.Replace((previous ?? String.Empty).Trim(), "\\s+", " ");
            return !String.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        private static bool ChangedCompany(string incoming, string previous)
        {
            return !String.IsNullOrWhiteSpace(incoming) && !String.IsNullOrWhiteSpace(previous) &&
                   !String.Equals(NormalizeCompanyName(incoming), NormalizeCompanyName(previous), StringComparison.OrdinalIgnoreCase);
        }

        private static bool ChangedSalary(string incoming, string previous)
        {
            if (String.IsNullOrWhiteSpace(incoming)) return false;
            return !String.Equals(NormalizeCardSalary(incoming), NormalizeCardSalary(previous), StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeCardSalary(string salary)
        {
            string value = NormalizeSalaryText(salary ?? String.Empty).Trim().ToUpperInvariant();
            value = value.Replace('–', '-').Replace('—', '-').Replace('−', '-').Replace('~', '-').Replace('～', '-').Replace('至', '-').Replace('到', '-');
            return Regex.Replace(value, "\\s+", String.Empty);
        }

        private static string ExtractJobId(string url)
        {
            if (String.IsNullOrWhiteSpace(url)) return null;
            Match m = Regex.Match(url, "/job_detail/([^/?#]+)", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            return Regex.Replace(m.Groups[1].Value, "\\.html$", String.Empty, RegexOptions.IgnoreCase);
        }

        private static double ConvertPayToK(string amountText, string unit)
        {
            double amount;
            if (!Double.TryParse(amountText, NumberStyles.Any, CultureInfo.InvariantCulture, out amount)) return 0;
            if (String.Equals(unit, "万", StringComparison.OrdinalIgnoreCase) || String.Equals(unit, "W", StringComparison.OrdinalIgnoreCase)) return amount * 10.0;
            if (String.Equals(unit, "千", StringComparison.OrdinalIgnoreCase) || String.Equals(unit, "K", StringComparison.OrdinalIgnoreCase)) return amount;
            if (String.Equals(unit, "元", StringComparison.OrdinalIgnoreCase)) return amount / 1000.0;
            return amount >= 1000 ? amount / 1000.0 : amount;
        }

        private static void AddDistinct(List<string> destination, List<string> source)
        {
            if (destination == null) return;
            foreach (string value in source ?? new List<string>())
                if (!String.IsNullOrWhiteSpace(value) && !destination.Any(x => String.Equals(x, value, StringComparison.OrdinalIgnoreCase))) destination.Add(value);
        }

        private static void MergeFields(JobRecord destination, JobRecord source)
        {
            if (destination.LastDetailCheckedUtc.HasValue && destination.LastDetailAvailability == null)
                destination.LastDetailAvailability = destination.Availability;
            if (!String.IsNullOrWhiteSpace(source.Title)) destination.Title = source.Title;
            if (!String.IsNullOrWhiteSpace(source.Company)) destination.Company = source.Company;
            if (source.ListingObservedThisSync)
            {
                destination.ListingSalaryText = source.ListingSalaryText ?? String.Empty;
                destination.ListingTitleText = source.ListingTitleText;
                destination.ListingCompanyText = source.ListingCompanyText;
                destination.ListingCityText = source.ListingCityText;
                destination.ListingLocationText = source.ListingLocationText;
                destination.ListingExperienceText = source.ListingExperienceText;
                destination.ListingEducationText = source.ListingEducationText;
                destination.ListingSummaryText = source.ListingSummaryText;
                destination.ListingPublishDateText = source.ListingPublishDateText;
            }
            if (!String.IsNullOrWhiteSpace(source.City)) destination.City = source.City;
            if (!String.IsNullOrWhiteSpace(source.LocationText)) destination.LocationText = source.LocationText;
            if (!String.IsNullOrWhiteSpace(source.Experience)) destination.Experience = source.Experience;
            if (!String.IsNullOrWhiteSpace(source.Education)) destination.Education = source.Education;
            if (source.LastDetailCheckedUtc.HasValue)
            {
                destination.LastDetailCheckedUtc = source.LastDetailCheckedUtc;
                destination.LastDetailAvailability = source.LastDetailAvailability ?? source.Availability;
            }
            bool detailRead = source.LastDetailCheckedUtc.HasValue && !IsDetailPageMissing(source);
            if (detailRead)
            {
                destination.DetailStatus = source.DetailStatus;
                destination.DetailHadCurrentListing = source.DetailHadCurrentListing;
                destination.ListingSalaryAtDetailCheck = source.ListingSalaryAtDetailCheck;
                destination.DetailSalaryText = source.DetailSalaryText ?? String.Empty;
            }
            if (source.ListingObservedThisSync)
            {
                if (!String.IsNullOrWhiteSpace(destination.ListingSalaryText)) destination.SalaryText = destination.ListingSalaryText;
                else if (!String.IsNullOrWhiteSpace(destination.DetailSalaryText)) destination.SalaryText = destination.DetailSalaryText;
                else destination.SalaryText = String.Empty;
            }
            if (detailRead && source.DetailHadCurrentListing.HasValue && !source.DetailHadCurrentListing.Value)
                destination.SalaryText = destination.DetailSalaryText ?? String.Empty;
            else if (detailRead && source.DetailHadCurrentListing.HasValue && source.DetailHadCurrentListing.Value)
                destination.SalaryText = !String.IsNullOrWhiteSpace(destination.ListingSalaryText)
                    ? destination.ListingSalaryText : destination.DetailSalaryText ?? String.Empty;
            bool sourceVerified = IsVerifiedDetail(source);
            bool destinationVerified = IsVerifiedDetail(destination);
            if (!String.IsNullOrWhiteSpace(source.Description))
            {
                if (sourceVerified)
                {
                    destination.Description = source.Description;
                    destination.DetailStatus = source.DetailStatus;
                }
                else if (!destinationVerified &&
                    (String.IsNullOrWhiteSpace(destination.Description) || source.Description.Length > destination.Description.Length))
                {
                    destination.Description = source.Description;
                }
            }
            if (!String.IsNullOrWhiteSpace(source.PublishDateText)) destination.PublishDateText = source.PublishDateText;
            if (source.PublishedDateUtc.HasValue) destination.PublishedDateUtc = source.PublishedDateUtc;
            if (source.RecruiterActivityObservedUtc.HasValue)
                ObserveRecruiterActivity(destination, source.RecruiterActivityText, source.RecruiterActivityObservedUtc.Value);
            if (!String.IsNullOrWhiteSpace(source.Availability)) destination.Availability = source.Availability;
        }

        private static bool IsVerifiedDetail(JobRecord job)
        {
            return job != null && !String.IsNullOrWhiteSpace(job.Description) &&
                ("read".Equals(job.DetailStatus, StringComparison.OrdinalIgnoreCase) ||
                 "inline".Equals(job.DetailStatus, StringComparison.OrdinalIgnoreCase));
        }
    }
}
