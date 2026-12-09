using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tool17;

internal static class CoreRulesTests
{
    private static int _passed;

    private static void Main()
    {
        try { RunAll(); }
        catch (Exception ex)
        {
            try { Console.Error.WriteLine("FAIL test harness | " + ex.GetType().FullName + " | " + ex.Message); }
            catch { }
            Environment.ExitCode = 1;
        }
    }

    private static void RunAll()
    {
        Run("salary range overlap", TestSalaryOverlap);
        Run("daily and hourly pay are screened using the monthly estimate", TestMonthlyPayEstimate);
        Run("saved BOSS salary digits match ordinary detail pay", TestBossSalaryDigits);
        Run("training negatives", TestTrainingNegatives);
        Run("training lead exclusion", TestTrainingLead);
        Run("dispatch negation", TestDispatchNegation);
        Run("dispatch exclusion", TestDispatchExclusion);
        Run("BOSS title-duty conflict and safe mention", TestRoleConflict);
        Run("AI operations title with sales quota duties is excluded while tool for sales is safe", TestOperationalSalesConflict);
        Run("JD keyword gate excludes unrelated full descriptions and leaves unread details for review", TestDescriptionKeywordGate);
        Run("unproven technical title remains reviewable until details", TestGenericTechnicalTitle);
        Run("agent application with evidence is recommendable", TestAgentRecommendation);
        Run("card city is compared with the configured city and ambiguous addresses remain reviewable", TestCityFilter);
        Run("reopening version 2 data reapplies the city filter while preserving dispositions", TestCityFilterUpgrade);
        Run("default workbench saves beside the executable and reopens the same data", TestPortableStore);
        Run("experience selection matches multiple page bands and can be cleared", TestExperienceSelection);
        Run("missing or unfamiliar experience remains reviewable", TestUnknownExperience);
        Run("salary placeholders are treated as missing", TestSalaryPlaceholder);
        Run("salary discrepancy goes to review", TestSalaryDiscrepancy);
        Run("overlapping advertised band with below-target fixed base goes to review", TestOverlappingFixedBase);
        Run("listing and detail salary disagreement keeps both values", TestListingDetailSalaryConflict);
        Run("new verified shorter JD replaces older longer JD", TestVerifiedJdPrecedence);
        Run("verified JD survives newer list preview", TestVerifiedJdSurvivesPreview);
        Run("company blocklist matches full names and can be removed without losing disposition", TestCompanyBlocklist);
        Run("editable exclusions match job titles and preserve disposition", TestTitleExclusions);
        Run("older workbenches apply title exclusions and keep a deliberately empty list on reopen", TestTitleExclusionPersistence);
        Run("older workbenches apply JD keywords and keep a deliberately empty list on reopen", TestDescriptionKeywordPersistence);
        Run("historic detail salary supersedes stale listing salary", TestHistoricDetailSalary);
        Run("listing/detail salary conflict is kept when both were read together", TestCurrentListingDetailSalaryConflict);
        Run("reappearing card that conflicts with a prior history detail is rechecked", TestReappearingCardAfterHistoricSalaryChange);
        Run("detail target plan checks due recommendations before new, unread and changed jobs", TestDetailTargetPlan);
        Run("excluded old jobs recheck on card change while blocked and offline jobs are skipped", TestExcludedOldJobRecheckEligibility);
        Run("recommendations use a three-day window and ordinary old jobs are not periodically checked", TestRecommendedRecheckWindow);
        Run("manual updates recheck unlisted pending reviews after the usual detail checks", TestManualUnlistedReviewRecheck);
        Run("duplicate cards across pages merge into one record", TestPagedCardDeduplication);
        Run("card snapshots avoid comparing a list summary with a full JD", TestCardSnapshotComparison);
        Run("offline jobs are excluded and return to active when listed again", TestOfflineAndReappearance);
        Run("missing detail stays pending across reopen and recovers through the latest listing link", TestMissingDetailAndRecovery);
        Run("pagination accepts only same BOSS search routes and preserves query intent", TestPaginationValidation);
        Run("same job ID merges while preserving first-seen and disposition", TestSameIdMerge);
        Run("different IDs retain separate records but share suspected group key", TestNearDuplicateKey);
        Run("China date boundary uses local calendar", TestChinaDateBoundary);
        Run("recruiter activity matches only supported windows across China midnight", TestRecruiterActivityWindow);
        Run("recruiter activity merge preserves the label and its own observation across reopen", TestRecruiterActivityMergeAndPersistence);
        Console.WriteLine("PASS " + _passed + " core cases; exit code " + Environment.ExitCode);
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception ex)
        {
            Environment.ExitCode = 1;
            Console.WriteLine("FAIL " + name + " | " + ex.GetType().FullName + " | " + ex.Message);
        }
    }

    private static void TestPortableStore()
    {
        string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        string path = Path.Combine(directory, "workbench.json");
        Assert(!Directory.Exists(directory), "portable store test requires an isolated executable directory");
        try
        {
            WorkbenchStore store = WorkbenchStore.OpenDefault();
            store.Data.Settings.SearchTerms = new List<string> { "Portable test search" };
            store.Save();
            Assert(File.Exists(path), "expected the data file beside the executable");
            Assert(WorkbenchStore.OpenDefault().Data.Settings.SearchTerms.SequenceEqual(store.Data.Settings.SearchTerms),
                "expected the same search settings after reopening");
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    private static void TestSalaryOverlap()
    {
        double min;
        double max;
        Assert(JobRules.TryParseMonthlySalaryK("8-13K·13薪", out min, out max), "expected salary parse");
        Assert(min == 8 && max == 13, "expected parsed range 8–13");
        Assert(JobRules.TryParseMonthlySalaryK("8千-1.2万", out min, out max) && min == 8 && max == 12, "mixed units should normalize to K");
    }

    private static void TestMonthlyPayEstimate()
    {
        double min;
        double max;
        Assert(JobRules.TryParseMonthlySalaryK("300元/天", out min, out max) && min == 7.8 && max == 7.8, "day rate should use 26 working days");
        Assert(JobRules.TryParseMonthlySalaryK("250-350元/天", out min, out max) && min == 6.5 && max == 9.1, "daily range should retain both endpoints");
        Assert(JobRules.TryParseMonthlySalaryK("40-60元/小时", out min, out max) && min == 8.32 && max == 12.48, "hourly range should use 208 working hours");
        Assert(JobRules.FormatSalaryForComparison("250-350元/天") == "250-350元/天，折合约 6.5–9.1K/月", "display should retain the source rate and label the estimate");

        JobRecord low = GoodJob("Agent应用开发工程师", "负责开发智能体工作流", "5-30元/时");
        JobRules.Evaluate(low, UserSettings.CreateDefault());
        Assert(low.Decision == "exclude", "a read job below the monthly target must be excluded");
        Assert(ContainsEvidence(low, "1.04–6.24K/月"), "exclusion should show the converted range");

        JobRecord overlap = GoodJob("Agent应用开发工程师", "负责开发智能体工作流", "250-350元/天");
        overlap.Description = "";
        overlap.DetailStatus = "preview";
        JobRules.Evaluate(overlap, UserSettings.CreateDefault());
        Assert(overlap.Decision == "review", "a qualifying salary must not substitute for unread duties");
        Assert(ContainsEvidence(overlap, "6.5–9.1K/月"), "review should show the converted range");
    }

    private static void TestBossSalaryDigits()
    {
        double min;
        double max;
        Assert(JobRules.NormalizeSalaryText("\uE031\uE032\uE033\uE034\uE035\uE036\uE037\uE038\uE039\uE03A") == "0123456789", "known BOSS font digits should normalize");
        Assert(JobRules.TryParseMonthlySalaryK("\uE039-\uE032\uE034K·\uE032\uE034薪", out min, out max) && min == 8 && max == 13, "encoded 8–13K should match the target");
        Assert(JobRules.TryParseMonthlySalaryK("\uE036-\uE034\uE031元/时", out min, out max) && min == 1.04 && max == 6.24, "encoded hourly rates should be converted after decoding");
        Assert(!JobRules.TryParseMonthlySalaryK("\uE03B8-12K", out min, out max), "unknown encoded digits must not be treated as partial amounts");
        JobRecord job = GoodJob("Agent应用开发工程师", "负责基于RAG开发知识库问答", "\uE039-\uE032\uE034K");
        job.ListingSalaryText = job.SalaryText;
        job.DetailSalaryText = "8-13K";
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "recommend" && job.SalaryText == "8-13K" && job.ListingSalaryText == "8-13K", "equivalent listing and detail pay should recommend without a conflict");
    }

    private static void TestTrainingNegatives()
    {
        Assert(JobRules.FindTrainingLeadEvidence("公司提供入职培训，有导师带教，无需缴纳培训费") == null, "normal onboarding and no-fee wording must not exclude");
        Assert(JobRules.FindTrainingLeadEvidence("岗位不是培训引流，产品研发岗") == null, "negated phrase must not exclude");
    }

    private static void TestTrainingLead()
    {
        string evidence = JobRules.FindTrainingLeadEvidence("培训引流专员；岗位职责：电话邀约学员报名，推广培训课程");
        Assert(evidence != null && evidence.Contains("培训引流"), "explicit training lead-generation evidence expected");
    }

    private static void TestDispatchNegation()
    {
        JobRecord job = GoodJob("AI应用开发工程师", "负责基于RAG构建知识库问答并集成大模型。非劳务派遣。", "8-12K");
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision != "exclude", "explicit non-dispatch wording must not exclude");
    }

    private static void TestDispatchExclusion()
    {
        JobRecord job = GoodJob("AI应用开发工程师", "该岗位为劳务派遣，负责基于RAG构建知识库问答。", "8-12K");
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "exclude", "explicit labor dispatch must exclude");
    }

    private static void TestRoleConflict()
    {
        string conflict = JobRules.FindSalesRoleConflict("AI工程师", "抖音运营专员 岗位职责：拍摄短视频、维护账号并电话邀约客户购买服务");
        Assert(conflict != null, "role assignment at start of duties should be treated as mismatch");
        string safe = JobRules.FindSalesRoleConflict("AI工具开发工程师", "为抖音运营专员开发内容分析和排期工具，负责RAG检索");
        Assert(safe == null, "a tool built for an operations role must not be mistaken for recruiting that role");
    }

    private static void TestOperationalSalesConflict()
    {
        JobRecord bad = GoodJob("AI应用开发/运营专员", "使用AI工具设计营销素材，负责陌拜拓客、电话邀约、签单，达成销售业绩", "8-12K");
        JobRules.Evaluate(bad, UserSettings.CreateDefault());
        Assert(bad.Decision == "exclude", "operations title with explicit prospecting, signing and sales quotas should be excluded");

        JobRecord good = GoodJob("AI应用开发工程师", "为销售人员开发智能签单工具，负责RAG检索与大模型集成", "8-12K");
        JobRules.Evaluate(good, UserSettings.CreateDefault());
        Assert(good.Decision == "recommend", "a software role building tools for sales staff is not itself a sales job");
    }

    private static void TestDescriptionKeywordGate()
    {
        UserSettings settings = UserSettings.CreateDefault();
        settings.DescriptionKeywords = JobRules.CleanKeywordTerms(new[] { "RAG", " ＲＡＧ ", " AI 应用 " });
        Assert(settings.DescriptionKeywords.SequenceEqual(new[] { "RAG", "AI 应用" }), "equivalent keywords should be deduplicated");

        JobRecord job = GoodJob("AI应用开发工程师", "负责搭建报表，日常使用AI工具提升团队工作效率。", "8-12K");
        job.SearchTerms.Add("RAG");
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "exclude" && ContainsEvidence(job, "JD 正文未命中"), "job title and source query should not count as a JD match");

        job.DetailStatus = "preview";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "review", "an unverified card should stay eligible for detail collection");

        job.DetailStatus = "read";
        job.Title = "珠心算老师";
        job.Description = "";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "review" && !ContainsEvidence(job, "JD 正文未命中"), "an empty detail should not be treated as a completed keyword check");

        job.Title = "AI应用开发工程师";
        job.Description = "使用 FRAGMENT 模板，维护报表。";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "exclude" && ContainsEvidence(job, "JD 正文未命中"), "an English keyword must not match inside a longer word");

        job.Description = "负责用 ｒａｇ 构建问答，并开发ＡＩ 应用。";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "recommend" && ContainsEvidence(job, "JD 关键词命中：RAG"), "one normalized hit in a real JD should pass the gate");

        job.Title = "AI工程师";
        job.Description = "日常使用AI工具提升团队工作效率。";
        settings.DescriptionKeywords.Clear();
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "review", "when keywords are disabled, generic AI usage still needs review");
    }

    private static void TestGenericTechnicalTitle()
    {
        JobRecord job = GoodJob("后端开发工程师", "", "8-12K");
        job.DetailStatus = "preview";
        job.SearchTerms.Add("AI应用开发");
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "review", "generic technical title can hide Agent duties in the unvisited detail page");
    }

    private static void TestAgentRecommendation()
    {
        JobRecord job = GoodJob("Agent应用开发工程师", "负责基于RAG构建企业知识库问答服务，集成大模型API并搭建智能体工作流。", "8-13K");
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "recommend", "strong role, city, overlapping pay, and detail evidence should recommend");
    }

    private static void TestCityFilter()
    {
        UserSettings settings = UserSettings.CreateDefault();
        JobRecord job = GoodJob("Agent应用开发工程师", "负责开发智能体工作流", "8-12K");
        foreach (string city in new[] { "广州", "江门", "东莞", "石家庄", "青岛", "大理白族自治州" })
        {
            job.ListingCityText = city;
            job.ListingLocationText = city + "·开发区";
            job.City = job.LocationText = city + "厦门大厦 点击查看地图";
            JobRules.Evaluate(job, settings);
            Assert(job.Decision == "exclude" && ContainsEvidence(job, "职位地点为" + city + "，目标城市为厦门"), "the city on the card should take precedence over a city name embedded in a street or building name");
        }

        settings.City = "东莞市";
        job.ListingCityText = "东莞";
        job.ListingLocationText = "东莞";
        job.City = job.LocationText = "东莞鸿禧中心-A区A305 点击查看地图";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "recommend", "the configured city and its administrative suffix should match the listing label");

        settings.City = "厦门";
        job.ListingLocationText = "东莞·远程";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "review" && ContainsEvidence(job, "地点注明远程"), "an explicitly remote opening should still be reviewable");

        job.ListingCityText = job.ListingLocationText = null;
        job.City = job.LocationText = "软件园二期";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "review" && ContainsEvidence(job, "地点信息不足"), "an address without a city should not be assumed to be out of town");

        job.City = "厦门";
        job.LocationText = "厦门·软件园二期";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "recommend", "a legacy record with a matching location should still qualify");
    }

    private static void TestCityFilterUpgrade()
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tool17-city-upgrade-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            WorkbenchStore old = new WorkbenchStore(path);
            old.Data.Version = 2;
            JobRecord job = GoodJob("Agent应用开发工程师", "负责开发智能体工作流", "8-12K");
            job.ListingCityText = "石家庄";
            job.ListingLocationText = "石家庄·裕华区";
            job.City = job.LocationText = "石家庄裕华区昌泰电科谷";
            job.Decision = "review";
            job.Disposition = "contacted";
            job.LastSeenUtc = job.FirstObservedUtc;
            old.Data.Jobs.Add(job);
            old.Save();

            WorkbenchStore upgraded = WorkbenchStore.Open(path);
            Assert(upgraded.LoadError == null && upgraded.Data.Version == WorkbenchData.CurrentVersion, "opening older data should run and save the migration");
            JobRecord reopened = WorkbenchStore.Open(path).Data.Jobs.Single();
            Assert(reopened.Decision == "exclude" && reopened.Disposition == "contacted", "the new city decision should persist alongside manual handling");
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }

    private static void TestExperienceSelection()
    {
        UserSettings settings = UserSettings.CreateDefault();
        JobRecord job = GoodJob("AI应用开发工程师", "负责基于RAG构建知识库应用并集成大模型。", "8-12K");
        settings.ExperienceFilters.Add("经验不限");
        settings.ExperienceFilters.Add("1-3年");
        job.Experience = "1 至 3 年";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "recommend" && ContainsEvidence(job, "工作经验符合"), "a selected band should match after normalization");

        job.Experience = "无需工作经验";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "recommend", "an explicitly selected no-experience requirement should match");

        job.Experience = "3-5年";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "exclude" && ContainsEvidence(job, "页面要求 3-5年"), "a different band should be excluded with evidence");

        settings.ExperienceFilters.Clear();
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "recommend", "clearing the selection should restore a previously excluded job");
    }

    private static void TestUnknownExperience()
    {
        UserSettings settings = UserSettings.CreateDefault();
        settings.ExperienceFilters.Add("经验不限");
        JobRecord job = GoodJob("Agent应用开发工程师", "负责开发RAG知识库和智能体工作流。", "8-12K");
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "review" && ContainsEvidence(job, "未读取到工作经验"), "missing experience is not a no-experience requirement");

        job.Experience = "2年以上";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "review" && ContainsEvidence(job, "2年以上"), "unfamiliar bands should remain reviewable with the original value");

        settings.ExperienceFilters = null;
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "recommend", "legacy settings with no experience field should remain unrestricted");
    }

    private static void TestSalaryPlaceholder()
    {
        JobRecord job = GoodJob("AI应用开发工程师", "负责基于RAG构建知识库应用并集成大模型。", "元");
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "review" && ContainsEvidence(job, "薪资未显示"), "visible placeholder should be reported as unknown salary");
    }

    private static void TestSalaryDiscrepancy()
    {
        JobRecord job = GoodJob("AI应用开发工程师", "负责开发RAG知识库问答，卡片写综合8-12K，底薪4K加绩效。", "8-12K");
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "review", "lower fixed base against displayed range must go to review");
        Assert(ContainsEvidence(job, "薪资口径待核实"), "salary evidence should be visible");
    }

    private static void TestOverlappingFixedBase()
    {
        JobRecord job = GoodJob("AI应用开发工程师", "负责开发RAG知识库问答，底薪4K加绩效，页面薪资7-13K。", "7-13K");
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "review", "7–13K overlaps the target, but fixed 4K base conflicts with displayed range");
        Assert(ContainsEvidence(job, "薪资口径待核实"), "fixed-base evidence should be visible");
    }

    private static void TestListingDetailSalaryConflict()
    {
        JobRecord job = GoodJob("AI应用开发工程师", "负责RAG知识库应用开发", "7-13K");
        job.ListingSalaryText = "7-13K";
        job.DetailSalaryText = "8-12K";
        job.DetailHadCurrentListing = true;
        job.ListingSalaryAtDetailCheck = "7-13K";
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "review", "different listed and detailed bands should be reviewed even when both overlap the target");
        Assert(ContainsEvidence(job, "职位卡写“7-13K”，详情页写“8-12K”"), "both exact salary sources should be shown");
    }

    private static void TestVerifiedJdPrecedence()
    {
        JobRecord oldJob = GoodJob("AI应用开发工程师", "负责企业内部平台、RAG知识库和大模型应用开发；编写完整技术文档并维护系统。", "8-12K");
        oldJob.JobId = "jd-update";
        oldJob.DetailStatus = "read";
        JobRecord latest = GoodJob("AI应用开发工程师", "抖音运营专员 岗位职责：陌拜拓客、电话邀约和签单。", "8-12K");
        latest.JobId = oldJob.JobId;
        latest.DetailStatus = "read";
        JobRules.MergeBatch(new List<JobRecord> { oldJob }, new List<JobRecord> { latest }, DateTime.UtcNow, UserSettings.CreateDefault());
        Assert(oldJob.Description == latest.Description, "latest verified nonblank JD must replace older longer text");
        Assert(oldJob.Decision == "exclude", "newer verified sales duties must affect the rule decision");
    }

    private static void TestVerifiedJdSurvivesPreview()
    {
        JobRecord oldJob = GoodJob("AI应用开发工程师", "负责基于RAG构建知识库应用并集成大模型。", "8-12K");
        oldJob.JobId = "jd-preview";
        oldJob.DetailStatus = "read";
        string verified = oldJob.Description;
        JobRecord preview = GoodJob("AI应用开发工程师", "列表卡片上的较长摘要，只展示一般平台技术标签，不是职位详情。", "8-12K");
        preview.JobId = oldJob.JobId;
        preview.DetailStatus = "preview";
        JobRules.MergeBatch(new List<JobRecord> { oldJob }, new List<JobRecord> { preview }, DateTime.UtcNow, UserSettings.CreateDefault());
        Assert(oldJob.Description == verified, "newer list preview must not overwrite a verified JD");
        Assert(oldJob.DetailStatus == "read", "verified detail status must remain intact");
    }

    private static void TestCompanyBlocklist()
    {
        UserSettings settings = UserSettings.CreateDefault();
        settings.BlockedCompanies.Add(" 厦门星河有限公司 ");
        JobRecord job = GoodJob("Agent应用开发工程师", "负责构建RAG知识库并集成大模型。", "8-12K");
        job.Company = "厦门 星河有限公司";
        job.Disposition = "contacted";
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "exclude" && ContainsEvidence(job, "公司已在屏蔽名单"), "matching normalized full name should be excluded by the user blocklist");
        Assert(job.Disposition == "contacted", "blocklist filtering must preserve manual disposition");

        settings.BlockedCompanies.Clear();
        JobRules.Evaluate(job, settings);
        Assert(job.Decision == "recommend" && job.Disposition == "contacted", "removing the company should restore normal screening without resetting disposition");

        Assert(!JobRules.IsCompanyBlocked("厦门星河集团有限公司", new[] { "厦门星河有限公司" }), "a longer company name must not match a blocked full name");
        Assert(!JobRules.IsCompanyBlocked("ACME C有限公司", new[] { "ACME C++有限公司" }), "normalization must preserve distinguishing punctuation such as plus signs");
        Assert(JobRules.IsCompanyBlocked("Acme  C++有限公司", new[] { "ACME C++有限公司" }), "case and whitespace can be normalized for an exact full-name match");
    }

    private static void TestHistoricDetailSalary()
    {
        DateTime now = new DateTime(2026, 11, 22, 4, 0, 0, DateTimeKind.Utc);
        JobRecord oldJob = GoodJob("Agent应用开发工程师", "负责基于RAG构建知识库应用并集成大模型。", "6-8K");
        oldJob.JobId = "history-salary";
        oldJob.ListingSalaryText = "6-8K";
        oldJob.DetailSalaryText = "6-8K";
        oldJob.DetailHadCurrentListing = false;
        oldJob.LastDetailCheckedUtc = now.AddDays(-10);
        oldJob.Disposition = "contacted";
        JobRecord refresh = GoodJob(oldJob.Title, oldJob.Description, "10-12K");
        refresh.JobId = oldJob.JobId;
        refresh.ListingObservedThisSync = false;
        refresh.ListingSalaryText = oldJob.ListingSalaryText;
        refresh.DetailSalaryText = "10-12K";
        refresh.DetailHadCurrentListing = false;
        refresh.ListingSalaryAtDetailCheck = String.Empty;
        refresh.LastDetailCheckedUtc = now;
        refresh.SalaryText = "10-12K";
        List<JobRecord> records = new List<JobRecord> { oldJob };
        JobRules.MergeBatch(records, new List<JobRecord> { refresh }, now, UserSettings.CreateDefault());
        Assert(oldJob.ListingSalaryText == "6-8K", "historical listing quote can remain as source history");
        Assert(oldJob.SalaryText == "10-12K", "detail opened from history should use its new salary as the current screening value");
        Assert(oldJob.Decision == "recommend", "stale listing quote must not create a false card/detail conflict");
        Assert(oldJob.Disposition == "contacted", "a detail recheck must preserve manual disposition");
    }

    private static void TestCurrentListingDetailSalaryConflict()
    {
        JobRecord current = GoodJob("Agent应用开发工程师", "负责RAG知识库应用开发。", "7-13K");
        current.ListingSalaryText = "7-13K";
        current.DetailSalaryText = "8-12K";
        current.DetailHadCurrentListing = true;
        current.ListingSalaryAtDetailCheck = "7-13K";
        JobRules.Evaluate(current, UserSettings.CreateDefault());
        Assert(current.Decision == "review" && ContainsEvidence(current, "职位卡写“7-13K”，详情页写“8-12K”"), "same-round card and detail disagreement should remain reviewable");

        JobRecord legacy = GoodJob(current.Title, current.Description, "7-13K");
        legacy.ListingSalaryText = "7-13K";
        legacy.DetailSalaryText = "8-12K";
        JobRules.Evaluate(legacy, UserSettings.CreateDefault());
        Assert(legacy.Decision == "review", "legacy records with both salary sources must retain their previous conflict evidence");

        JobRecord historic = GoodJob(current.Title, current.Description, "8-12K");
        historic.ListingSalaryText = "7-13K";
        historic.DetailSalaryText = "8-12K";
        historic.DetailHadCurrentListing = false;
        historic.ListingSalaryAtDetailCheck = String.Empty;
        JobRules.Evaluate(historic, UserSettings.CreateDefault());
        Assert(historic.Decision == "recommend", "a historical listing/detail mismatch should not be presented as current evidence");
    }

    private static void TestReappearingCardAfterHistoricSalaryChange()
    {
        DateTime now = new DateTime(2026, 11, 22, 4, 0, 0, DateTimeKind.Utc);
        JobRecord previous = GoodJob("Agent应用开发工程师", "负责开发RAG应用。", "10-12K");
        previous.JobId = "history-salary-reappears";
        previous.ListingObservedThisSync = false;
        previous.ListingSalaryText = "10-12K";
        previous.ListingTitleText = previous.Title;
        previous.ListingCompanyText = previous.Company;
        previous.ListingCityText = previous.City;
        previous.ListingLocationText = previous.LocationText;
        previous.ListingExperienceText = previous.Experience;
        previous.ListingEducationText = previous.Education;
        previous.ListingSummaryText = "AI应用开发";
        previous.ListingPublishDateText = previous.PublishDateText;
        previous.DetailSalaryText = "16K";
        previous.DetailHadCurrentListing = false;
        previous.ListingSalaryAtDetailCheck = String.Empty;
        previous.LastDetailCheckedUtc = now.AddDays(-1);

        JobRecord currentCard = GoodJob(previous.Title, "列表摘要", "10-12K");
        currentCard.JobId = previous.JobId;
        currentCard.ListingObservedThisSync = true;
        currentCard.ListingSalaryText = "10-12K";
        currentCard.ListingTitleText = previous.ListingTitleText;
        currentCard.ListingCompanyText = previous.ListingCompanyText;
        currentCard.ListingCityText = previous.ListingCityText;
        currentCard.ListingLocationText = previous.ListingLocationText;
        currentCard.ListingExperienceText = previous.ListingExperienceText;
        currentCard.ListingEducationText = previous.ListingEducationText;
        currentCard.ListingSummaryText = previous.ListingSummaryText;
        currentCard.ListingPublishDateText = previous.ListingPublishDateText;

        Assert(JobRules.HasCardInfoChanged(currentCard, previous), "the reappearing 10K card conflicts with the latest independent 16K detail evidence");
        List<JobRecord> targets = JobRules.SelectDetailTargets(new List<JobRecord> { currentCard }, new List<JobRecord> { previous }, now, UserSettings.CreateDefault());
        Assert(targets.Count == 1 && targets[0].JobId == previous.JobId,
            "a reappearing card with unchanged card snapshot must still be refreshed when its salary disagrees with the latest history detail");
    }

    private static void TestDetailTargetPlan()
    {
        DateTime now = new DateTime(2026, 11, 22, 4, 0, 0, DateTimeKind.Utc);
        List<JobRecord> stored = new List<JobRecord>();
        for (int i = 0; i < 7; i++)
        {
            JobRecord old = GoodJob("Agent应用开发工程师 " + i, "负责构建RAG知识库应用并集成大模型。", "8-12K");
            old.JobId = "old-" + i;
            old.Url = "https://www.zhipin.com/job_detail/old-" + i + ".html";
            old.DetailStatus = "read";
            old.LastDetailCheckedUtc = now.AddDays(-(10 + i));
            old.ListingTitleText = old.Title;
            old.ListingCompanyText = old.Company;
            old.ListingCityText = old.City;
            old.ListingLocationText = old.LocationText;
            old.ListingExperienceText = old.Experience;
            old.ListingEducationText = old.Education;
            old.ListingSummaryText = "研发标签";
            old.ListingPublishDateText = old.PublishDateText;
            JobRules.Evaluate(old, UserSettings.CreateDefault());
            stored.Add(old);
        }
        List<JobRecord> targets = JobRules.SelectDetailTargets(new List<JobRecord>(), stored, now, UserSettings.CreateDefault());
        Assert(targets.Count == 7, "all overdue recommendations should be checked, including jobs absent from search");
        Assert(targets[0].JobId == "old-6" && targets[6].JobId == "old-0", "oldest detail checks should be selected first");

        List<JobRecord> visibleOldCards = new List<JobRecord>();
        foreach (JobRecord old in stored)
        {
            JobRecord card = GoodJob(old.Title, "列表摘要", "8-12K");
            card.JobId = old.JobId;
            card.Url = old.Url;
            card.ListingObservedThisSync = true;
            card.ListingSalaryText = "8-12K";
            card.ListingTitleText = old.ListingTitleText;
            card.ListingCompanyText = old.ListingCompanyText;
            card.ListingCityText = old.ListingCityText;
            card.ListingLocationText = old.ListingLocationText;
            card.ListingExperienceText = old.ListingExperienceText;
            card.ListingEducationText = old.ListingEducationText;
            card.ListingSummaryText = old.ListingSummaryText;
            card.ListingPublishDateText = old.ListingPublishDateText;
            card.DetailStatus = "preview";
            card.Decision = "recommend";
            visibleOldCards.Add(card);
        }
        List<JobRecord> visibleTargets = JobRules.SelectDetailTargets(visibleOldCards, stored, now, UserSettings.CreateDefault());
        Assert(visibleTargets.Count == 7 && visibleTargets[0] == visibleOldCards[6] && visibleTargets[6] == visibleOldCards[0],
            "recommendation priority must sort by stored check times before mapping to current card snapshots");

        List<JobRecord> newJobs = new List<JobRecord>();
        for (int i = 0; i < 7; i++)
        {
            JobRecord fresh = GoodJob("Agent应用开发工程师 新岗 " + i, "负责构建RAG知识库应用并集成大模型。", "8-12K");
            fresh.JobId = "new-" + i;
            fresh.Url = "https://www.zhipin.com/job_detail/new-" + i + ".html";
            fresh.DetailStatus = "preview";
            fresh.Decision = "review";
            newJobs.Add(fresh);
        }
        Assert(JobRules.SelectDetailTargets(newJobs, new List<JobRecord>(), now, UserSettings.CreateDefault()).Count == 7, "new jobs should still be checked");

        List<JobRecord> unreadOldJobs = new List<JobRecord>();
        for (int i = 0; i < 6; i++)
        {
            JobRecord unread = GoodJob("Agent应用开发工程师 未读 " + i, "列表摘要", "8-12K");
            unread.JobId = "unread-" + i;
            unread.Url = "https://www.zhipin.com/job_detail/unread-" + i + ".html";
            unread.DetailStatus = "preview";
            unread.Decision = "review";
            unreadOldJobs.Add(unread);
        }
        Assert(JobRules.SelectDetailTargets(new List<JobRecord>(), unreadOldJobs, now, UserSettings.CreateDefault()).Count == 6,
            "old unread details should still be checked");

        JobRecord changed = GoodJob("Agent应用开发工程师 0", "预览摘要", "9-12K");
        changed.JobId = stored[0].JobId;
        changed.Url = stored[0].Url;
        changed.ListingObservedThisSync = true;
        changed.ListingTitleText = stored[0].ListingTitleText;
        changed.ListingCompanyText = stored[0].ListingCompanyText;
        changed.ListingCityText = stored[0].ListingCityText;
        changed.ListingLocationText = stored[0].ListingLocationText;
        changed.ListingExperienceText = stored[0].ListingExperienceText;
        changed.ListingEducationText = stored[0].ListingEducationText;
        changed.ListingSummaryText = stored[0].ListingSummaryText;
        changed.ListingPublishDateText = stored[0].ListingPublishDateText;
        changed.ListingSalaryText = "9-12K";
        changed.Decision = "recommend";
        List<JobRecord> changedTargets = JobRules.SelectDetailTargets(newJobs.Concat(new[] { changed }).ToList(),
            stored.Concat(unreadOldJobs).ToList(), now, UserSettings.CreateDefault());
        Assert(changedTargets.Count == 20 && changedTargets[0].JobId == "old-6" && changedTargets[6] == changed,
            "overdue recommendations must precede new and unread details, and a changed recommendation must be read only once");

        stored[0].LastDetailCheckedUtc = now.AddDays(-1);
        JobRecord excludedChanged = GoodJob(stored[0].Title, "列表摘要", "15-20K");
        excludedChanged.JobId = stored[0].JobId;
        excludedChanged.Url = stored[0].Url;
        excludedChanged.Decision = "exclude";
        excludedChanged.ListingObservedThisSync = true;
        excludedChanged.ListingSalaryText = "15-20K";
        excludedChanged.ListingTitleText = stored[0].ListingTitleText;
        excludedChanged.ListingCompanyText = stored[0].ListingCompanyText;
        excludedChanged.ListingCityText = stored[0].ListingCityText;
        excludedChanged.ListingLocationText = stored[0].ListingLocationText;
        excludedChanged.ListingExperienceText = stored[0].ListingExperienceText;
        excludedChanged.ListingEducationText = stored[0].ListingEducationText;
        excludedChanged.ListingSummaryText = stored[0].ListingSummaryText;
        excludedChanged.ListingPublishDateText = stored[0].ListingPublishDateText;
        List<JobRecord> excludedChangedTargets = JobRules.SelectDetailTargets(new List<JobRecord> { excludedChanged }, stored, now, UserSettings.CreateDefault());
        Assert(excludedChangedTargets.Any(x => x.JobId == excludedChanged.JobId), "a salary change to an excluded range must still refresh a previously verified old job");
    }

    private static void TestExcludedOldJobRecheckEligibility()
    {
        DateTime now = new DateTime(2026, 11, 22, 4, 0, 0, DateTimeKind.Utc);
        JobRecord previous = GoodJob("Agent应用开发工程师", "负责开发RAG应用。", "10-12K");
        previous.JobId = "excluded-old";
        previous.LastDetailCheckedUtc = now.AddDays(-1);
        previous.DetailStatus = "read";
        previous.ListingSalaryText = "10-12K";
        previous.ListingTitleText = previous.Title;
        previous.ListingCompanyText = previous.Company;
        previous.ListingCityText = previous.City;
        previous.ListingLocationText = previous.LocationText;
        previous.ListingExperienceText = previous.Experience;
        previous.ListingEducationText = previous.Education;
        previous.ListingSummaryText = "AI应用开发";
        JobRules.Evaluate(previous, UserSettings.CreateDefault());

        JobRecord currentCard = GoodJob(previous.Title, "列表摘要", "15-20K");
        currentCard.JobId = previous.JobId;
        currentCard.Url = previous.Url;
        currentCard.ListingObservedThisSync = true;
        currentCard.ListingSalaryText = "15-20K";
        currentCard.ListingTitleText = previous.ListingTitleText;
        currentCard.ListingCompanyText = previous.ListingCompanyText;
        currentCard.ListingCityText = previous.ListingCityText;
        currentCard.ListingLocationText = previous.ListingLocationText;
        currentCard.ListingExperienceText = previous.ListingExperienceText;
        currentCard.ListingEducationText = previous.ListingEducationText;
        currentCard.ListingSummaryText = previous.ListingSummaryText;
        currentCard.ListingPublishDateText = previous.ListingPublishDateText;
        JobRules.Evaluate(currentCard, UserSettings.CreateDefault());
        Assert(currentCard.Decision == "exclude", "the current card should still be excluded by ordinary salary rules (decision=" + currentCard.Decision + ", salary=" + currentCard.SalaryText + ", evidence=" + String.Join("; ", currentCard.Evidence ?? new List<string>()) + ")");
        List<JobRecord> targets = JobRules.SelectDetailTargets(new List<JobRecord> { currentCard }, new List<JobRecord> { previous }, now, UserSettings.CreateDefault());
        Assert(targets.Count == 1 && targets[0].JobId == previous.JobId, "old-job change recheck eligibility must not inherit the initial exclude decision");

        UserSettings blockedSettings = UserSettings.CreateDefault();
        blockedSettings.BlockedCompanies.Add(previous.Company);
        targets = JobRules.SelectDetailTargets(new List<JobRecord> { currentCard }, new List<JobRecord> { previous }, now, blockedSettings);
        Assert(!targets.Any(x => x.JobId == previous.JobId), "an explicitly blacklisted company must remain outside old-job rechecks");

        previous.Availability = "offline";
        currentCard.Availability = "active";
        currentCard.SalaryText = "10-12K";
        currentCard.ListingSalaryText = "10-12K";
        targets = JobRules.SelectDetailTargets(new List<JobRecord> { currentCard }, new List<JobRecord> { previous }, now, UserSettings.CreateDefault());
        Assert(targets.Any(x => x.JobId == previous.JobId), "a closed old job that reappears in the current listing may be rechecked");
    }

    private static void TestRecommendedRecheckWindow()
    {
        DateTime now = new DateTime(2026, 11, 22, 4, 0, 0, DateTimeKind.Utc);
        UserSettings settings = UserSettings.CreateDefault();
        settings.BlockedCompanies.Add("屏蔽公司有限公司");
        List<JobRecord> stored = new List<JobRecord>();
        foreach (string id in new[] { "legacy", "due", "exact", "fresh", "review", "excluded", "handled", "blocked" })
        {
            JobRecord old = GoodJob("Agent应用开发工程师 " + id, "负责开发RAG应用。", "8-12K");
            old.JobId = id;
            old.Url = "https://www.zhipin.com/job_detail/" + id + ".html";
            old.Decision = "recommend";
            old.LastDetailCheckedUtc = now.AddDays(-14);
            if (id == "legacy") old.LastDetailCheckedUtc = null;
            if (id == "due") old.LastDetailCheckedUtc = now.AddDays(-3).AddMinutes(-1);
            if (id == "exact") old.LastDetailCheckedUtc = now.AddDays(-3);
            if (id == "fresh") old.LastDetailCheckedUtc = now.AddDays(-2);
            if (id == "review") old.Decision = "review";
            if (id == "excluded") old.Decision = "exclude";
            if (id == "handled") old.Disposition = "contacted";
            if (id == "blocked") old.Company = "屏蔽公司有限公司";
            stored.Add(old);
        }
        List<JobRecord> targets = JobRules.SelectDetailTargets(new List<JobRecord>(), stored, now, settings);
        Assert(targets.Select(job => job.JobId).SequenceEqual(new[] { "legacy", "due" }),
            "only unprocessed recommendations older than three days or without a timestamp should be rechecked based on age");
    }

    private static void TestManualUnlistedReviewRecheck()
    {
        DateTime now = new DateTime(2026, 12, 4, 4, 0, 0, DateTimeKind.Utc);
        UserSettings settings = UserSettings.CreateDefault();
        settings.BlockedCompanies.Add("屏蔽公司有限公司");
        List<JobRecord> stored = new List<JobRecord>();
        foreach (string id in new[] { "missing", "listed", "processed", "excluded", "blocked", "offline", "unread", "due" })
        {
            JobRecord job = GoodJob("AI工程师 " + id, "负责技术支持。", "8-12K");
            job.JobId = id;
            job.Url = "https://www.zhipin.com/job_detail/" + id + ".html";
            job.Decision = "review";
            job.LastDetailCheckedUtc = now.AddHours(-1);
            if (id == "processed") job.Disposition = "reviewed";
            if (id == "excluded") job.Decision = "exclude";
            if (id == "blocked") job.Company = "屏蔽公司有限公司";
            if (id == "offline") job.Availability = "offline";
            if (id == "unread") job.DetailStatus = "preview";
            if (id == "due")
            {
                job.Decision = "recommend";
                job.LastDetailCheckedUtc = now.AddDays(-4);
            }
            stored.Add(job);
        }
        List<JobRecord> listed = new List<JobRecord> { stored.Single(job => job.JobId == "listed") };
        List<JobRecord> automatic = JobRules.SelectDetailTargets(listed, stored, now, settings);
        List<JobRecord> manual = JobRules.SelectDetailTargets(listed, stored, now, settings, recheckUnlistedReviews: true);
        Assert(automatic.Select(job => job.JobId).SequenceEqual(new[] { "due", "unread" }),
            "scheduled updates should use the existing queue");
        Assert(manual.Select(job => job.JobId).SequenceEqual(new[] { "due", "unread", "missing" }),
            "manual updates should add only eligible unseen reviews, keeping priorities and avoiding duplicate detail reads");
    }

    private static void TestCardSnapshotComparison()
    {
        JobRecord previous = GoodJob("AI工程师", "完整职责正文：负责开发RAG知识库应用并集成大模型。", "8-12K");
        previous.JobId = "card-snapshot";
        previous.DetailStatus = "read";
        previous.ListingTitleText = "AI工程师";
        previous.ListingCompanyText = previous.Company;
        previous.ListingSalaryText = "8-12K";
        previous.ListingLocationText = "厦门·湖里区";
        previous.ListingExperienceText = "1-3年";
        previous.ListingSummaryText = "AI应用开发";
        JobRecord current = GoodJob("AI工程师", "卡片摘要：AI应用开发", "8–12K");
        current.JobId = previous.JobId;
        current.ListingTitleText = "AI工程师";
        current.ListingCompanyText = current.Company;
        current.ListingSalaryText = "8–12K";
        current.ListingLocationText = "厦门·湖里区";
        current.ListingExperienceText = "1-3年";
        current.ListingSummaryText = "AI应用开发";
        Assert(!JobRules.HasCardInfoChanged(current, previous), "same listing snapshots should not be treated as changed because the stored JD is longer");
        current.ListingExperienceText = "3-5年";
        Assert(JobRules.HasCardInfoChanged(current, previous), "a visible experience change in the card snapshot should trigger immediate recheck");
    }

    private static void TestOfflineAndReappearance()
    {
        JobRecord job = GoodJob("Agent应用开发工程师", "负责构建RAG知识库应用并集成大模型。", "8-12K");
        DateTime now = DateTime.UtcNow;
        job.Availability = "offline";
        job.LastDetailCheckedUtc = now.AddDays(-1);
        job.Disposition = "reviewed";
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "exclude" && ContainsEvidence(job, "已下线"), "explicitly offline jobs must not remain recommendable");
        Assert(job.Disposition == "reviewed", "offline state must preserve manual disposition");

        JobRecord listed = GoodJob(job.Title, job.Description, job.SalaryText);
        listed.JobId = job.JobId;
        listed.Availability = "active";
        listed.DetailStatus = "preview";
        List<JobRecord> records = new List<JobRecord> { job };
        JobRules.MergeBatch(records, new List<JobRecord> { listed }, now, UserSettings.CreateDefault());
        Assert(job.Availability == "active" && job.LastDetailAvailability == "offline" && job.LastDetailCheckedUtc == now.AddDays(-1),
            "a list card alone must not turn the old offline check into a passed detail check");

        listed.DetailStatus = "read";
        listed.LastDetailCheckedUtc = now;
        listed.LastDetailAvailability = "active";
        JobRules.MergeBatch(records, new List<JobRecord> { listed }, now, UserSettings.CreateDefault());
        Assert(job.Availability == "active" && job.Decision == "recommend", "a job that reappears in current search results should return to active screening");
        Assert(job.LastDetailAvailability == "active" && job.LastDetailCheckedUtc == now, "a passed check should replace the old offline result and time");
        Assert(job.Disposition == "reviewed", "reappearance must preserve manual disposition");
    }

    private static void TestMissingDetailAndRecovery()
    {
        DateTime now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        UserSettings settings = UserSettings.CreateDefault();
        JobRecord job = GoodJob("Agent应用开发工程师", "负责开发 RAG 知识库和智能体工作流", "8-12K");
        job.JobId = "reappearing-detail";
        job.Url = "https://www.zhipin.com/job_detail/reappearing-detail.html?source=old";
        job.SourceUrls.Add(job.Url);
        job.Availability = "active";
        job.LastSeenUtc = now.AddDays(-1);
        job.LastDetailCheckedUtc = now.AddDays(-1);
        job.LastDetailAvailability = "active";
        job.DetailSalaryText = "8-12K";
        JobRules.Evaluate(job, settings);
        Assert(JobRules.IsUnprocessedRecommendation(job), "the saved job should start in recommendations");

        JobRecord card = GoodJob(job.Title, "列表摘要", "8-12K");
        card.JobId = job.JobId;
        card.Url = "https://www.zhipin.com/job_detail/reappearing-detail.html?source=new";
        card.DetailStatus = "preview";
        card.ListingObservedThisSync = true;
        card.ListingSalaryText = "8-12K";
        List<JobRecord> records = new List<JobRecord> { job };
        JobRules.RecordMissingDetailPage(card, now);
        JobRules.MergeBatch(records, new List<JobRecord> { card }, now, settings);
        Assert(job.Decision == "review" && !JobRules.IsUnprocessedRecommendation(job) && ContainsEvidence(job, "详情页不存在"),
            "a failed detail check should move a previously recommended job to pending review");
        Assert(job.Availability == "active" && job.DetailStatus == "read" && job.DetailSalaryText == "8-12K" && job.Description.Contains("RAG"),
            "a failed detail check should preserve historical detail and leave hiring status separate");

        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tool17-MissingDetail-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            WorkbenchStore store = new WorkbenchStore(path);
            store.Data.Settings = settings;
            store.Data.Jobs = records;
            store.Save();
            records = WorkbenchStore.Open(path).Data.Jobs;
            job = records.Single();
            Assert(JobRules.IsDetailPageMissing(job) && job.LastDetailCheckedUtc == now && job.Decision == "review",
                "the failed check and time should survive a restart");

            card.Url = "https://www.zhipin.com/job_detail/reappearing-detail.html?source=relisted";
            card.LastDetailCheckedUtc = null;
            card.LastDetailAvailability = null;
            List<JobRecord> listed = new List<JobRecord> { card };
            Assert(JobRules.SelectDetailTargets(listed, records, now.AddHours(1), settings).Single() == card,
                "when it is listed again, a missing detail should be rechecked through the current card");
            JobRules.MergeBatch(records, listed, now.AddHours(1), settings);
            Assert(job.Url == card.Url && job.SourceUrls.Count == 3 && JobRules.IsDetailPageMissing(job) && job.Decision == "review",
                "listing a different link should refresh the open button and retain the missing state until verified");

            card.Description = "负责开发 RAG 知识库和智能体工作流";
            card.DetailStatus = "read";
            card.LastDetailAvailability = "active";
            card.LastDetailCheckedUtc = now.AddHours(1);
            JobRules.MergeBatch(records, listed, now.AddHours(1), settings);
            Assert(!JobRules.IsDetailPageMissing(job) && JobRules.IsUnprocessedRecommendation(job),
                "a passed detail check should return a qualifying job to recommendations");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private static void TestPagedCardDeduplication()
    {
        DateTime now = DateTime.UtcNow;
        JobRecord firstPage = GoodJob("Agent应用开发工程师", "列表摘要", "8-12K");
        firstPage.JobId = "duplicate-across-pages";
        firstPage.Url = "https://www.zhipin.com/job_detail/duplicate-across-pages.html";
        JobRecord nextPage = GoodJob("Agent应用开发工程师", "列表摘要", "8-12K");
        nextPage.JobId = firstPage.JobId;
        nextPage.Url = "https://m.zhipin.com/job_detail/duplicate-across-pages.html";
        List<JobRecord> jobs = new List<JobRecord>();
        int added = JobRules.MergeBatch(jobs, new List<JobRecord> { firstPage, nextPage }, now, UserSettings.CreateDefault());
        Assert(added == 1 && jobs.Count == 1, "the same BOSS job returned on consecutive search pages must be stored once");
        Assert(jobs[0].SourceUrls.Count == 2, "both page source links should be retained for one merged ID");
    }

    private static void TestPaginationValidation()
    {
        string accepted;
        Assert(JobRules.TryValidateNextSearchPage("https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI", "https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI&page=2", out accepted), "same BOSS search URL with a page parameter should be followed");
        Assert(accepted.Contains("page=2"), "validated page URL should be retained");
        Assert(!JobRules.TryValidateNextSearchPage("https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI", "https://example.com/web/geek/jobs?city=101230200&query=AI&page=2", out accepted), "external pagination links must be rejected");
        Assert(!JobRules.TryValidateNextSearchPage("https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI", "https://www.zhipin.com/job_detail/123.html", out accepted), "detail links must not be treated as list pagination");
        Assert(!JobRules.TryValidateNextSearchPage("https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI", "https://www.zhipin.com/web/geek/jobs?city=101230200&query=Python&page=2", out accepted), "pagination must preserve the original search term");
        Assert(!JobRules.TryValidateNextSearchPage("https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI", "file://www.zhipin.com/web/geek/jobs?city=101230200&query=AI&page=2", out accepted), "non-HTTP(S) navigation must be rejected");
    }

    private static void TestSameIdMerge()
    {
        DateTime firstSeen = new DateTime(2026, 11, 12, 1, 0, 0, DateTimeKind.Utc);
        JobRecord oldJob = GoodJob("Python(AI方向)开发工程师", "负责AI应用开发", "10-15K");
        oldJob.JobId = "2a06d7221f5d3e6c0nR439m6F1BY";
        oldJob.Url = "https://www.zhipin.com/job_detail/2a06d7221f5d3e6c0nR439m6F1BY.html";
        oldJob.FirstObservedUtc = firstSeen;
        oldJob.Disposition = "contacted";
        oldJob.SourceUrls.Add(oldJob.Url);
        List<JobRecord> existing = new List<JobRecord> { oldJob };
        JobRecord incoming = GoodJob("Python(AI方向)开发工程师", "负责模型业务系统开发", "10-15K");
        incoming.JobId = oldJob.JobId;
        incoming.Url = "https://m.zhipin.com/job_detail/2a06d7221f5d3e6c0nR439m6F1BY.html";
        int added = JobRules.MergeBatch(existing, new List<JobRecord> { incoming }, firstSeen.AddDays(1), UserSettings.CreateDefault());
        Assert(added == 0 && existing.Count == 1, "same BOSS job ID should merge across www and m hosts");
        Assert(existing[0].FirstObservedUtc == firstSeen, "repeat observation must preserve first-seen");
        Assert(existing[0].Disposition == "contacted", "repeat observation must preserve user disposition");
        Assert(existing[0].SourceUrls.Count == 2, "both canonical source URLs must be preserved");
    }

    private static void TestNearDuplicateKey()
    {
        JobRecord first = GoodJob("AI应用开发工程师", "负责基于RAG开发应用", "8-12K");
        JobRecord second = GoodJob("AI应用开发工程师", "负责大模型工具开发", "10-15K");
        first.JobId = "one";
        second.JobId = "two";
        Assert(JobRules.GetStableKey(first) != JobRules.GetStableKey(second), "different job IDs must remain distinct records");
        Assert(JobRules.GetNearDuplicateKey(first) == JobRules.GetNearDuplicateKey(second), "same company/title/city should be groupable for review");
    }

    private static void TestChinaDateBoundary()
    {
        DateTime first = new DateTime(2026, 11, 12, 16, 30, 0, DateTimeKind.Utc);
        DateTime now = new DateTime(2026, 11, 12, 17, 0, 0, DateTimeKind.Utc);
        Assert(JobRules.IsChinaToday(first, now), "timestamps on the same China calendar date should match");
    }

    private static void TestRecruiterActivityWindow()
    {
        DateTime beforeMidnight = new DateTime(2026, 12, 2, 15, 59, 0, DateTimeKind.Utc);
        DateTime afterMidnight = beforeMidnight.AddMinutes(2);
        JobRecord job = new JobRecord();
        Assert(JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.Any, beforeMidnight), "existing jobs remain visible with no activity filter");
        Assert(!JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.LastThreeDays, beforeMidnight), "missing activity is not evidence");

        foreach (string label in new[] { "刚刚活跃", "今日活跃", "今天活跃", "在线" })
        {
            JobRules.ObserveRecruiterActivity(job, label, beforeMidnight);
            Assert(JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.Today, beforeMidnight), "a current same-day label qualifies today");
            Assert(!JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.Today, afterMidnight), "the current day follows China midnight");
            Assert(JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.LastThreeDays, afterMidnight.AddDays(1)), "a known calendar day qualifies through two following days");
            Assert(!JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.LastThreeDays, afterMidnight.AddDays(2)), "a known calendar day falls out on the third following day");
        }

        foreach (string label in new[] { "昨日活跃", "昨天活跃" })
        {
            JobRules.ObserveRecruiterActivity(job, label, beforeMidnight);
            Assert(!JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.Today, beforeMidnight), "a previous-day label never qualifies today");
            Assert(JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.LastThreeDays, afterMidnight), "a previous-day label still qualifies the day after observation");
            Assert(!JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.LastThreeDays, afterMidnight.AddDays(1)), "a previous-day label falls out two days after observation");
        }

        JobRules.ObserveRecruiterActivity(job, "3 日内活跃", beforeMidnight);
        Assert(!JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.Today, beforeMidnight), "three-day labels do not prove today's activity");
        Assert(JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.LastThreeDays, beforeMidnight), "BOSS's three-day bucket qualifies on the observation date");
        Assert(!JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.LastThreeDays, afterMidnight), "BOSS's broad bucket does not prove the next day's rolling window");
        Assert(!JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.LastThreeDays, beforeMidnight.AddMinutes(-1)), "a future observation must not qualify");
        foreach (string label in new[] { "本周活跃", "本月活跃", "今晨进入招聘页面" })
        {
            JobRules.ObserveRecruiterActivity(job, label, beforeMidnight);
            Assert(!JobRules.MatchesRecruiterActivity(job, RecruiterActivityFilter.LastThreeDays, beforeMidnight), "unsupported and broader labels do not qualify");
        }
    }

    private static void TestRecruiterActivityMergeAndPersistence()
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tool17-recruiter-activity-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            DateTime earlier = new DateTime(2026, 12, 2, 15, 59, 0, DateTimeKind.Utc);
            DateTime latest = earlier.AddMinutes(20);
            WorkbenchStore store = new WorkbenchStore(path);
            JobRecord existing = GoodJob("Agent应用开发", "开发RAG知识库应用", "8-12K");
            existing.JobId = "recruiter-activity";
            existing.FirstObservedUtc = earlier.AddDays(-1);
            existing.LastSeenUtc = existing.FirstObservedUtc;
            store.Data.Jobs.Add(existing);
            store.Save();
            store = WorkbenchStore.Open(path);
            Assert(!store.Data.Jobs[0].RecruiterActivityObservedUtc.HasValue, "legacy records reopen with optional activity fields unset");

            existing = store.Data.Jobs[0];
            existing.Disposition = "contacted";
            JobRecord first = new JobRecord { JobId = existing.JobId };
            JobRecord replacement = new JobRecord { JobId = existing.JobId };
            JobRecord missing = new JobRecord { JobId = existing.JobId };
            JobRules.ObserveRecruiterActivity(first, "今日活跃", earlier);
            JobRules.ObserveRecruiterActivity(replacement, "3 日内活跃", latest);
            JobRules.MergeBatch(store.Data.Jobs, new List<JobRecord> { first, replacement, first, missing }, latest.AddMinutes(4), store.Data.Settings);
            store.Save();

            JobRecord reopened = WorkbenchStore.Open(path).Data.Jobs.Single();
            Assert(reopened.RecruiterActivityText == "3 日内活跃" && reopened.RecruiterActivityObservedUtc == latest,
                "a newer observation replaces the prior label as a pair and survives empty or older reads and persistence");
            Assert(reopened.Disposition == "contacted", "activity does not change manual dispositions");
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }

    private static void TestTitleExclusions()
    {
        UserSettings settings = UserSettings.CreateDefault();
        const string duties = "负责开发 Agent 应用并实现 RAG 知识库问答";
        JobRecord fde = GoodJob("fde前沿部署工程师AI", duties, "8-12K");
        fde.Disposition = "reviewed";
        JobRules.Evaluate(fde, settings);
        Assert(fde.Decision == "exclude" && ContainsEvidence(fde, "FDE"), "lowercase FDE in a title should be excluded with evidence");

        JobRecord training = GoodJob("ＡＩ 训练师", duties, "8-12K");
        JobRules.Evaluate(training, settings);
        Assert(training.Decision == "exclude" && ContainsEvidence(training, "AI训练"), "AI training title should match across spacing and width");

        JobRecord other = GoodJob("Agent应用开发工程师（AFDE）", duties + "，与 FDE 和 AI 训练团队协作", "8-12K");
        JobRules.Evaluate(other, settings);
        Assert(other.Decision == "recommend", "matches inside other ASCII words or in the description should not be excluded");

        settings.ExcludedTitleTerms = JobRules.CleanKeywordTerms(new[] { " ", " RAG开发 ", "ＲＡＧ 开发" });
        Assert(settings.ExcludedTitleTerms.SequenceEqual(new[] { "RAG开发" }), "equivalent terms should be deduplicated");
        JobRules.Evaluate(fde, settings);
        Assert(fde.Decision == "recommend" && fde.Disposition == "reviewed", "removing a term should restore ordinary screening and preserve disposition");
        JobRecord rag = GoodJob("RAG 开发工程师", duties, "8-12K");
        JobRules.Evaluate(rag, settings);
        Assert(rag.Decision == "exclude" && ContainsEvidence(rag, "RAG开发"), "an added term should apply on reevaluation");
    }

    private static void TestTitleExclusionPersistence()
    {
        string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tool17-TitleExclusions-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            WorkbenchStore legacy = new WorkbenchStore(file);
            legacy.Data.Settings.ExcludedTitleTerms = null;
            JobRecord oldJob = GoodJob("AI训练师", "开发 Agent 应用和 RAG 知识库", "8-12K");
            oldJob.LastSeenUtc = oldJob.FirstObservedUtc;
            JobRules.Evaluate(oldJob, legacy.Data.Settings);
            Assert(oldJob.Decision == "recommend", "legacy fixture should start as recommended");
            legacy.Data.Jobs.Add(oldJob);
            legacy.Save();

            WorkbenchStore migrated = WorkbenchStore.Open(file);
            Assert(migrated.Data.Settings.ExcludedTitleTerms.SequenceEqual(new[] { "FDE", "AI训练" }), "old settings should receive the two defaults");
            Assert(migrated.Data.Jobs.Single().Decision == "exclude", "existing job should be reevaluated on migration");
            Assert(WorkbenchStore.Open(file).Data.Jobs.Single().Decision == "exclude", "migrated decision should be saved");

            migrated.Data.Settings.ExcludedTitleTerms.Clear();
            JobRules.Evaluate(migrated.Data.Jobs.Single(), migrated.Data.Settings);
            migrated.Save();

            WorkbenchStore reopened = WorkbenchStore.Open(file);
            Assert(reopened.Data.Settings.ExcludedTitleTerms.Count == 0, "an explicitly cleared list should stay empty");
            Assert(reopened.Data.Jobs.Single().Decision == "recommend", "clearing exclusions should restore ordinary screening across restarts");
        }
        finally
        {
            File.Delete(file);
            File.Delete(file + ".tmp");
        }
    }

    private static void TestDescriptionKeywordPersistence()
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tool17-DescriptionKeywords-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            WorkbenchStore legacy = new WorkbenchStore(path);
            legacy.Data.Settings.DescriptionKeywords = null;
            JobRecord job = GoodJob("AI应用专员", "日常使用办公软件和AI工具提高效率。", "8-12K");
            job.Decision = "review";
            job.LastSeenUtc = job.FirstObservedUtc;
            legacy.Data.Jobs.Add(job);
            legacy.Save();

            WorkbenchStore migrated = WorkbenchStore.Open(path);
            Assert(migrated.Data.Settings.DescriptionKeywords.Contains("RAG"), "legacy stores should receive the default keywords");
            Assert(migrated.Data.Jobs.Single().Decision == "exclude", "migration must re-evaluate existing complete descriptions");

            migrated.Data.Settings.DescriptionKeywords.Clear();
            JobRules.Evaluate(migrated.Data.Jobs.Single(), migrated.Data.Settings);
            migrated.Save();
            WorkbenchStore reopened = WorkbenchStore.Open(path);
            Assert(reopened.Data.Settings.DescriptionKeywords.Count == 0 && reopened.Data.Jobs.Single().Decision == "review",
                "a deliberately empty list should disable JD exclusion across reopen");
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }

    private static JobRecord GoodJob(string title, string description, string salary)
    {
        return new JobRecord
        {
            JobId = "test-id",
            Title = title,
            Company = "厦门示例科技",
            City = "厦门",
            LocationText = "厦门·湖里区",
            SalaryText = salary,
            Url = "https://www.zhipin.com/job_detail/test-id.html",
            Description = description,
            DetailStatus = "read",
            FirstObservedUtc = DateTime.UtcNow
        };
    }

    private static bool ContainsEvidence(JobRecord job, string text)
    {
        foreach (string item in job.Evidence ?? new List<string>())
            if (item != null && item.Contains(text)) return true;
        return false;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
