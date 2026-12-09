using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Tool17
{
    public enum RecruiterActivityFilter
    {
        Any,
        Today,
        LastThreeDays
    }

    [DataContract]
    public sealed class WorkbenchData
    {
        public const int CurrentVersion = 3;
        [DataMember(Order = 1)] public int Version { get; set; }
        [DataMember(Order = 2)] public UserSettings Settings { get; set; }
        [DataMember(Order = 3)] public List<JobRecord> Jobs { get; set; }
        [DataMember(Order = 4)] public DateTime? LastSyncUtc { get; set; }
        [DataMember(Order = 5)] public DateTime? LastStatusAtUtc { get; set; }
        [DataMember(Order = 6)] public string LastStatus { get; set; }
        [DataMember(Order = 7)] public DateTime? LastSyncAttemptUtc { get; set; }
        [DataMember(Order = 8)] public bool SyncPaused { get; set; }
        [DataMember(Order = 9, EmitDefaultValue = false)] public string LastCollectionStatus { get; set; }

        public static WorkbenchData CreateDefault()
        {
            return new WorkbenchData
            {
                Version = CurrentVersion,
                Settings = UserSettings.CreateDefault(),
                Jobs = new List<JobRecord>(),
                LastStatus = "请先切到“BOSS 网页”标签手动登录，然后点击“立即更新”。"
            };
        }
    }

    [DataContract]
    public sealed class UserSettings
    {
        [DataMember(Order = 1)] public List<string> SearchTerms { get; set; }
        [DataMember(Order = 2)] public string City { get; set; }
        [DataMember(Order = 3)] public string CityCode { get; set; }
        [DataMember(Order = 4)] public int SalaryMinK { get; set; }
        [DataMember(Order = 5)] public int SalaryMaxK { get; set; }
        [DataMember(Order = 6)] public bool AutoSync { get; set; }
        [DataMember(Order = 7)] public int SyncIntervalHours { get; set; }
        [DataMember(Order = 8)] public List<string> ExperienceFilters { get; set; }
        [DataMember(Order = 9)] public List<string> BlockedCompanies { get; set; }
        [DataMember(Order = 10)] public List<string> ExcludedTitleTerms { get; set; }
        [DataMember(Order = 11)] public List<string> DescriptionKeywords { get; set; }

        public static UserSettings CreateDefault()
        {
            return new UserSettings
            {
                SearchTerms = new List<string> { "Agent应用开发", "AI应用开发", "智能体开发" },
                City = "厦门",
                CityCode = "101230200",
                SalaryMinK = 8,
                SalaryMaxK = 12,
                AutoSync = true,
                SyncIntervalHours = 12,
                ExperienceFilters = new List<string>(),
                BlockedCompanies = new List<string>(),
                ExcludedTitleTerms = new List<string> { "FDE", "AI训练" },
                DescriptionKeywords = new List<string>
                {
                    "Agent", "Agentic", "智能体", "RAG", "LLM", "大模型", "生成式AI", "AI应用", "AI相关系统", "AI模块",
                    "AI自动化", "AI全栈", "AI运维", "模型集成", "模型接入", "提示词", "知识库问答", "知识库检索", "知识库开发",
                    "构建知识库", "搭建知识库", "长期记忆", "工作流编排", "工作流搭建", "智能助手", "物联网", "IoT", "嵌入式",
                    "全栈", "软件开发", "软件编程", "软件工程", "系统开发", "系统的开发", "前端开发", "后端开发", "Python工具", "自动化开发"
                }
            };
        }
    }

    [DataContract]
    public sealed class JobRecord
    {
        [DataMember(Order = 1)] public string StableKey { get; set; }
        [DataMember(Order = 2)] public string JobId { get; set; }
        [DataMember(Order = 3)] public string Title { get; set; }
        [DataMember(Order = 4)] public string Company { get; set; }
        [DataMember(Order = 5)] public string SalaryText { get; set; }
        [DataMember(Order = 6)] public string City { get; set; }
        [DataMember(Order = 7)] public string LocationText { get; set; }
        [DataMember(Order = 8)] public string Experience { get; set; }
        [DataMember(Order = 9)] public string Education { get; set; }
        [DataMember(Order = 10)] public string Url { get; set; }
        [DataMember(Order = 11)] public List<string> SourceUrls { get; set; }
        [DataMember(Order = 12)] public List<string> SearchTerms { get; set; }
        [DataMember(Order = 13)] public string Description { get; set; }
        [DataMember(Order = 14)] public string PublishDateText { get; set; }
        [DataMember(Order = 15)] public DateTime? PublishedDateUtc { get; set; }
        [DataMember(Order = 16)] public DateTime FirstObservedUtc { get; set; }
        [DataMember(Order = 17)] public DateTime LastSeenUtc { get; set; }
        [DataMember(Order = 18)] public string DetailStatus { get; set; }
        [DataMember(Order = 19)] public string Decision { get; set; }
        [DataMember(Order = 20)] public List<string> Evidence { get; set; }
        [DataMember(Order = 22)] public string Disposition { get; set; }
        [DataMember(Order = 23)] public DateTime? DispositionAtUtc { get; set; }
        [DataMember(Order = 24)] public int? SalaryMinK { get; set; }
        [DataMember(Order = 25)] public int? SalaryMaxK { get; set; }
        [DataMember(Order = 26)] public string ListingSalaryText { get; set; }
        [DataMember(Order = 27)] public string DetailSalaryText { get; set; }
        [DataMember(Order = 28)] public DateTime? LastDetailCheckedUtc { get; set; }
        [DataMember(Order = 29)] public string Availability { get; set; }
        [DataMember(Order = 30)] public bool? DetailHadCurrentListing { get; set; }
        [DataMember(Order = 31)] public string ListingSalaryAtDetailCheck { get; set; }
        [DataMember(Order = 32)] public string ListingTitleText { get; set; }
        [DataMember(Order = 33)] public string ListingCompanyText { get; set; }
        [DataMember(Order = 34)] public string ListingCityText { get; set; }
        [DataMember(Order = 35)] public string ListingLocationText { get; set; }
        [DataMember(Order = 36)] public string ListingExperienceText { get; set; }
        [DataMember(Order = 37)] public string ListingEducationText { get; set; }
        [DataMember(Order = 38)] public string ListingSummaryText { get; set; }
        [DataMember(Order = 39)] public string ListingPublishDateText { get; set; }
        [DataMember(Order = 40, EmitDefaultValue = false)] public string LastDetailAvailability { get; set; }
        [DataMember(Order = 41, EmitDefaultValue = false)] public string RecruiterActivityText { get; set; }
        [DataMember(Order = 42, EmitDefaultValue = false)] public DateTime? RecruiterActivityObservedUtc { get; set; }
        [IgnoreDataMember] public bool ListingObservedThisSync { get; set; }

        public JobRecord()
        {
            SourceUrls = new List<string>();
            SearchTerms = new List<string>();
            Evidence = new List<string>();
            DetailStatus = "preview";
            Decision = "review";
            Disposition = "none";
        }
    }

    [DataContract]
    public sealed class CollectorResult
    {
        [DataMember(Name = "state")] public string State { get; set; }
        [DataMember(Name = "message")] public string Message { get; set; }
        [DataMember(Name = "jobs")] public List<CapturedJob> Jobs { get; set; }
        [DataMember(Name = "pageType")] public string PageType { get; set; }
        [DataMember(Name = "pageUrl")] public string PageUrl { get; set; }
        [DataMember(Name = "nextPageUrl")] public string NextPageUrl { get; set; }
        [DataMember(Name = "canClickNextPage")] public bool CanClickNextPage { get; set; }
        [DataMember(Name = "listLoading")] public bool ListLoading { get; set; }
        [DataMember(Name = "availability")] public string Availability { get; set; }
        [IgnoreDataMember] public DateTime ObservedUtc { get; set; }
    }

    [DataContract]
    public sealed class CapturedJob
    {
        [DataMember(Name = "jobId")] public string JobId { get; set; }
        [DataMember(Name = "title")] public string Title { get; set; }
        [DataMember(Name = "company")] public string Company { get; set; }
        [DataMember(Name = "salaryText")] public string SalaryText { get; set; }
        [DataMember(Name = "city")] public string City { get; set; }
        [DataMember(Name = "locationText")] public string LocationText { get; set; }
        [DataMember(Name = "experience")] public string Experience { get; set; }
        [DataMember(Name = "education")] public string Education { get; set; }
        [DataMember(Name = "url")] public string Url { get; set; }
        [DataMember(Name = "description")] public string Description { get; set; }
        [DataMember(Name = "publishDateText")] public string PublishDateText { get; set; }
        [DataMember(Name = "availability")] public string Availability { get; set; }
        [DataMember(Name = "recruiterActivityText")] public string RecruiterActivityText { get; set; }
    }
}
