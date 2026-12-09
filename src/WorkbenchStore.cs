using System;
using System.IO;
using System.Runtime.Serialization.Json;

namespace Tool17
{
    public sealed class WorkbenchStore
    {
        private readonly string _filePath;
        public string LoadError { get; private set; }
        public bool WriteBlocked { get; private set; }
        public WorkbenchData Data { get; private set; }

        public WorkbenchStore(string filePath)
        {
            _filePath = filePath;
            Data = WorkbenchData.CreateDefault();
        }

        internal static string DataDirectory
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data"); }
        }

        public static WorkbenchStore OpenDefault()
        {
            return Open(Path.Combine(DataDirectory, "workbench.json"));
        }

        public static WorkbenchStore Open(string filePath)
        {
            WorkbenchStore store = new WorkbenchStore(filePath);
            if (!File.Exists(filePath)) return store;
            bool addKeywordDefaults;
            try
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(WorkbenchData));
                using (FileStream stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    store.Data = serializer.ReadObject(stream) as WorkbenchData;
                if (store.Data == null) throw new InvalidDataException("本地数据文件内容为空");
                addKeywordDefaults = store.Data.Settings == null || store.Data.Settings.ExcludedTitleTerms == null ||
                    store.Data.Settings.DescriptionKeywords == null;
                if (store.Data.Settings == null) store.Data.Settings = UserSettings.CreateDefault();
                if (store.Data.Jobs == null) store.Data.Jobs = new System.Collections.Generic.List<JobRecord>();
                if (store.Data.Settings.SearchTerms == null) store.Data.Settings.SearchTerms = UserSettings.CreateDefault().SearchTerms;
                if (store.Data.Settings.BlockedCompanies == null) store.Data.Settings.BlockedCompanies = new System.Collections.Generic.List<string>();
                if (store.Data.Settings.ExcludedTitleTerms == null) store.Data.Settings.ExcludedTitleTerms = UserSettings.CreateDefault().ExcludedTitleTerms;
                if (store.Data.Settings.DescriptionKeywords == null) store.Data.Settings.DescriptionKeywords = UserSettings.CreateDefault().DescriptionKeywords;
            }
            catch (Exception ex)
            {
                store.Data = WorkbenchData.CreateDefault();
                string backupPath = filePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
                try
                {
                    File.Copy(filePath, backupPath, false);
                    store.LoadError = "无法读取已有本地数据；原文件已备份到 " + backupPath + "，错误：" + ex.Message;
                }
                catch (Exception backupError)
                {
                    store.WriteBlocked = true;
                    store.LoadError = "无法读取或备份已有本地数据，本次禁用保存以保护原文件：" + backupError.Message;
                }
                return store;
            }

            bool upgradeVersion = store.Data.Version < WorkbenchData.CurrentVersion;
            bool recheckAllJobs = upgradeVersion || addKeywordDefaults;
            bool reparsed = recheckAllJobs;
            foreach (JobRecord job in store.Data.Jobs)
            {
                if (job == null || (!recheckAllJobs && !JobRules.NormalizeStoredSalary(job))) continue;
                JobRules.Evaluate(job, store.Data.Settings);
                reparsed = true;
            }
            if (reparsed)
            {
                if (upgradeVersion) store.Data.Version = WorkbenchData.CurrentVersion;
                try { store.Save(); }
                catch (Exception ex) { store.LoadError = "已重新筛选本地职位，保存失败：" + ex.Message; }
            }
            return store;
        }

        public void Save()
        {
            if (WriteBlocked) throw new InvalidOperationException("本地数据读取失败且备份未完成，已阻止写入以保护原文件");
            string directory = Path.GetDirectoryName(_filePath);
            if (!String.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temporaryPath = _filePath + ".tmp";
            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(WorkbenchData));
            using (FileStream stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                serializer.WriteObject(stream, Data);
                stream.Flush(true);
            }
            if (File.Exists(_filePath)) File.Replace(temporaryPath, _filePath, null);
            else File.Move(temporaryPath, _filePath);
        }
    }
}
