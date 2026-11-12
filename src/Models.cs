using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Tool17
{
    [DataContract]
    public sealed class WorkbenchData
    {
        public const int CurrentVersion = 2;
        [DataMember(Order = 1)] public int Version { get; set; }
        [DataMember(Order = 2)] public UserSettings Settings { get; set; }
        [DataMember(Order = 3)] public List<JobRecord> Jobs { get; set; }
        [DataMember(Order = 4)] public DateTime? LastSyncUtc { get; set; }
        [DataMember(Order = 5)] public DateTime? LastStatusAtUtc { get; set; }
        [DataMember(Order = 6)] public string LastStatus { get; set; }
        [DataMember(Order = 7)] public DateTime? LastSyncAttemptUtc { get; set; }
        [DataMember(Order = 8)] public bool SyncPaused { get; set; }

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
                ExperienceFilters = new List<string>()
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
    }
}
