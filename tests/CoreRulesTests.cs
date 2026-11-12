using System;
using System.Collections.Generic;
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
        Run("generic AI tool mention goes to review", TestGenericAiReview);
        Run("unproven technical title remains reviewable until details", TestGenericTechnicalTitle);
        Run("agent application with evidence is recommendable", TestAgentRecommendation);
        Run("experience selection matches multiple page bands and can be cleared", TestExperienceSelection);
        Run("missing or unfamiliar experience remains reviewable", TestUnknownExperience);
        Run("salary placeholders are treated as missing", TestSalaryPlaceholder);
        Run("salary discrepancy goes to review", TestSalaryDiscrepancy);
        Run("overlapping advertised band with below-target fixed base goes to review", TestOverlappingFixedBase);
        Run("listing and detail salary disagreement keeps both values", TestListingDetailSalaryConflict);
        Run("new verified shorter JD replaces older longer JD", TestVerifiedJdPrecedence);
        Run("verified JD survives newer list preview", TestVerifiedJdSurvivesPreview);
        Run("same job ID merges while preserving first-seen and disposition", TestSameIdMerge);
        Run("different IDs retain separate records but share suspected group key", TestNearDuplicateKey);
        Run("China date boundary uses local calendar", TestChinaDateBoundary);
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

    private static void TestGenericAiReview()
    {
        JobRecord job = GoodJob("AI工程师", "日常使用AI工具提升团队工作效率。", "8-12K");
        JobRules.Evaluate(job, UserSettings.CreateDefault());
        Assert(job.Decision == "review", "generic AI mention lacks application-development duties");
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
