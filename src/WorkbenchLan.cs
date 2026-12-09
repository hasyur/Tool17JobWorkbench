using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;

namespace Tool17
{
    public sealed partial class WorkbenchForm
    {
        private const int LanPageSize = 30;
        private LanWorkbenchServer _lanServer;
        private ComboBox _lanAddressBox;
        private Button _lanToggleButton;
        private Button _lanRefreshButton;
        private Button _lanCopyButton;
        private Button _lanCopySetupButton;
        private Label _lanStatusLabel;
        private Label _lanSetupLabel;
        private TextBox _lanLinkBox;
        private TextBox _lanSetupBox;
        private int _lanJobsRevision;
        private int _lanSettingsRevision = 1;
        private string _lanCollectionStatus;
        private readonly Dictionary<string, List<DisplayEntry>> _unfilteredLanEntries = new Dictionary<string, List<DisplayEntry>>();

        private TabPage BuildLanWorkbenchPage()
        {
            TabPage page = new TabPage("局域网工作台");
            Panel outer = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(26) };
            page.Controls.Add(outer);
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            outer.Controls.Add(layout);

            AddSettingHeader(layout, "在其他设备打开求职工作台");
            AddControlRow(layout, new Label
            {
                AutoSize = true,
                Text = "同一局域网内可以查看和处理岗位、修改搜索设置。BOSS 登录与采集留在这台电脑。"
            });
            int addressRow = layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = "主机地址", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, addressRow);
            FlowLayoutPanel addressFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            layout.Controls.Add(addressFlow, 1, addressRow);
            _lanAddressBox = new ComboBox { Name = "LanAddress", Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
            _lanAddressBox.SelectedIndexChanged += delegate { UpdateLanSetup(); };
            addressFlow.Controls.Add(_lanAddressBox);
            _lanRefreshButton = new Button { Text = "刷新地址", AutoSize = true };
            _lanRefreshButton.Click += delegate { RefreshLanAddresses(); };
            addressFlow.Controls.Add(_lanRefreshButton);
            _lanToggleButton = new Button { Text = "开启", AutoSize = true };
            _lanToggleButton.Click += delegate { if (_lanServer == null) StartLanWorkbench(); else StopLanWorkbench(); };
            addressFlow.Controls.Add(_lanToggleButton);
            _lanStatusLabel = new Label { Name = "LanShareStatus", Text = "未开启", AutoSize = true, MaximumSize = new Size(900, 0) };
            AddControlRow(layout, _lanStatusLabel);

            AddSettingRow(layout, "带授权的访问链接", out _lanLinkBox);
            _lanLinkBox.Name = "LanAccessLink";
            _lanLinkBox.ReadOnly = true;
            _lanCopyButton = new Button { Text = "复制访问链接", AutoSize = true, Enabled = false };
            _lanCopyButton.Click += delegate { CopyLanText(_lanLinkBox.Text, "已复制访问链接。"); };
            AddControlRow(layout, _lanCopyButton);
            AddControlRow(layout, new Label
            {
                AutoSize = true,
                MaximumSize = new Size(900, 0),
                Text = "访问链接可读取与修改工作台数据，请只发给可信的人。HTTP 链接请在可信的专用网络使用。关闭共享后，旧链接失效。"
            });

            _lanSetupLabel = new Label { AutoSize = true, MaximumSize = new Size(900, 0) };
            AddControlRow(layout, _lanSetupLabel);
            _lanSetupBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, Height = 85, ScrollBars = ScrollBars.Vertical };
            AddControlRow(layout, _lanSetupBox);
            _lanCopySetupButton = new Button { Text = "复制放行命令", AutoSize = true };
            _lanCopySetupButton.Click += delegate { CopyLanText(_lanSetupBox.Text, "已复制放行命令。"); };
            AddControlRow(layout, _lanCopySetupButton);

            RefreshLanAddresses();
            return page;
        }

        private void RefreshLanAddresses()
        {
            LanBinding previous = _lanAddressBox.SelectedItem as LanBinding;
            _lanAddressBox.Items.Clear();
            try
            {
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces()
                    .Where(net => net.OperationalStatus == OperationalStatus.Up &&
                        net.NetworkInterfaceType != NetworkInterfaceType.Loopback && net.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .OrderByDescending(net => net.GetIPProperties().GatewayAddresses.Any(gateway =>
                        gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any))))
                {
                    foreach (UnicastIPAddressInformation unicast in adapter.GetIPProperties().UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask == null ||
                            unicast.IPv4Mask.Equals(IPAddress.Any) || IPAddress.IsLoopback(unicast.Address)) continue;
                        _lanAddressBox.Items.Add(new LanBinding(adapter.Name, unicast.Address, unicast.IPv4Mask));
                    }
                }
            }
            catch (NetworkInformationException)
            {
                _lanStatusLabel.Text = "未能读取全部网卡地址，可以选择仅本机验证。";
            }
            _lanAddressBox.Items.Add(new LanBinding("仅本机", null, null));
            LanBinding match = previous == null ? null : _lanAddressBox.Items.Cast<LanBinding>().FirstOrDefault(item => item.Prefix == previous.Prefix);
            _lanAddressBox.SelectedItem = match ?? _lanAddressBox.Items[0];
        }

        private void UpdateLanSetup()
        {
            LanBinding binding = _lanAddressBox.SelectedItem as LanBinding;
            bool requiresSetup = binding != null && !binding.IsLocalhost;
            _lanSetupBox.Visible = requiresSetup;
            _lanCopySetupButton.Visible = requiresSetup;
            _lanSetupLabel.Text = requiresSetup
                ? "首次用此地址共享时，将主机连接设为专用网络。在管理员 Windows PowerShell 运行下方两行，再开启工作台。"
                : "仅本机用于在本电脑预览，无需添加 Windows 放行规则。";
            if (!requiresSetup) return;
            string user;
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) user = identity.Name.Replace("'", "''");
            _lanSetupBox.Text = String.Format(CultureInfo.InvariantCulture,
                "netsh http add urlacl 'url={0}' 'user={1}' listen=yes delegate=no\r\n" +
                "New-NetFirewallRule -Name 'Tool17JobWorkbench-LAN-{2}' -DisplayName 'Tool17 局域网工作台 ({2})' " +
                "-Direction Inbound -Action Allow -Profile Private -Protocol TCP -LocalAddress '{2}' -LocalPort {3} -RemoteAddress LocalSubnet",
                binding.Prefix, user, binding.Address, LanWorkbenchServer.Port);
        }

        private void CopyLanText(string value, string message)
        {
            if (String.IsNullOrEmpty(value)) return;
            try
            {
                Clipboard.SetText(value);
                _lanStatusLabel.Text = message;
            }
            catch (ExternalException)
            {
                _lanStatusLabel.Text = "剪贴板正在使用。请选中文本手动复制，或稍后重试。";
            }
        }

        private void StartLanWorkbench()
        {
            LanBinding binding = _lanAddressBox.SelectedItem as LanBinding;
            if (binding == null) return;
            LanWorkbenchServer server = null;
            try
            {
                string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "web");
                server = new LanWorkbenchServer(binding.Prefix, folder, binding.Allows, DispatchLanRequestAsync);
                server.Start();
                _lanServer = server;
            }
            catch (HttpListenerException ex)
            {
                if (server != null) server.Dispose();
                _lanStatusLabel.Text = ex.NativeErrorCode == 5 && !binding.IsLocalhost
                    ? "未开启：Windows 尚未授权此地址。请运行下方放行命令后重试。"
                    : "未开启：无法监听 " + binding.Prefix + "（" + ex.Message + "）。";
                return;
            }
            catch (IOException)
            {
                if (server != null) server.Dispose();
                _lanStatusLabel.Text = "未开启：找不到完整的网页文件。请检查程序文件夹中的 web 目录。";
                return;
            }
            _lanLinkBox.Text = server.AccessLink;
            _lanToggleButton.Text = "关闭";
            _lanAddressBox.Enabled = false;
            _lanRefreshButton.Enabled = false;
            _lanCopyButton.Enabled = true;
            _lanStatusLabel.Text = binding.IsLocalhost ? "已开启，仅本机可访问。" : "已开启，可以把访问链接发给同一局域网内的设备。";
        }

        private void StopLanWorkbench()
        {
            if (_lanServer == null) return;
            LanWorkbenchServer server = _lanServer;
            _lanServer = null;
            server.Dispose();
            _lanLinkBox.Clear();
            _lanToggleButton.Text = "开启";
            _lanAddressBox.Enabled = true;
            _lanRefreshButton.Enabled = true;
            _lanCopyButton.Enabled = false;
            _lanStatusLabel.Text = "已关闭，旧访问链接已失效。";
        }

        private Task<LanReply> DispatchLanRequestAsync(LanWorkbenchServer server, HttpListenerRequest request, byte[] body)
        {
            TaskCompletionSource<LanReply> result = new TaskCompletionSource<LanReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (_lanServer != server)
                    {
                        result.SetResult(LanReply.Error(503, "局域网工作台已关闭。"));
                        return;
                    }
                    try { result.SetResult(HandleLanRequest(request, body)); }
                    catch (Exception ex) { result.SetException(ex); }
                }));
            }
            catch (InvalidOperationException)
            {
                result.SetResult(LanReply.Error(503, "局域网工作台已关闭。"));
            }
            return result.Task;
        }

        private LanReply HandleLanRequest(HttpListenerRequest request, byte[] body)
        {
            string path = request.Url.AbsolutePath;
            bool isRead = request.HttpMethod == "GET";
            if (path == "/api/settings") return isRead
                ? LanReply.Ok(LanSettings.FromUserSettings(_store.Data.Settings), SettingsETag())
                : WriteLanSettings(request.Headers["If-Match"], body);
            if (path == "/api/disposition") return isRead
                ? LanReply.Error(405, "请使用 POST 更新处理状态。") : WriteLanDisposition(body);
            if (path != "/api/state" && path != "/api/jobs" && path != "/api/job")
                return LanReply.Error(404, "未找到此接口。");
            if (!isRead) return LanReply.Error(405, "请使用 GET 读取数据。");

            DateTime nowUtc = DateTime.UtcNow;
            if (_activityViewsDate != JobRules.GetChinaDate(nowUtc)) RefreshActivityViews(nowUtc);
            if (path == "/api/state") return LanReply.Ok(new LanState
            {
                LastSyncUtc = _store.Data.LastSyncUtc.HasValue ? _store.Data.LastSyncUtc.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) : null,
                Status = LanCollectionStatus(),
                Collecting = _isSyncing,
                SyncPaused = _store.Data.SyncPaused,
                Revision = _lanJobsRevision.ToString(CultureInfo.InvariantCulture)
            });

            List<DisplayEntry> entries = GetLanEntries(request.QueryString["view"], nowUtc);
            if (entries == null) return LanReply.Error(400, "未知的岗位分类。");
            if (path == "/api/job")
            {
                DisplayEntry entry = FindLanEntry(entries, request.QueryString["key"]);
                if (entry == null) return LanReply.Error(404, "此岗位已从当前分类移出，请刷新列表。");
                LanJobDetail detail = BuildLanJob(new LanJobDetail(), entry);
                detail.Description = entry.Primary.Description ?? String.Empty;
                detail.Evidence = (entry.Primary.Evidence ?? Enumerable.Empty<string>()).ToArray();
                detail.Url = SafeBossUrl(entry.Primary.Url);
                return LanReply.Ok(detail);
            }

            int offset = 0;
            string rawOffset = request.QueryString["offset"];
            if (rawOffset != null && !Int32.TryParse(rawOffset, NumberStyles.None, CultureInfo.InvariantCulture, out offset))
                return LanReply.Error(400, "分页位置须为非负整数。");
            return LanReply.Ok(new LanJobs
            {
                Items = entries.Skip(offset).Take(LanPageSize).Select(entry => BuildLanJob(new LanJobItem(), entry)).ToArray(),
                Total = entries.Count,
                Offset = offset
            });
        }

        private string SettingsETag() { return "\"" + _lanSettingsRevision.ToString(CultureInfo.InvariantCulture) + "\""; }

        private string LanCollectionStatus()
        {
            if (_lanCollectionStatus != null) return _lanCollectionStatus;
            if (_store.Data.LastCollectionStatus != null) return _store.Data.LastCollectionStatus;
            string oldStatus = _store.Data.LastStatus ?? String.Empty;
            if (oldStatus.Length > 0 && oldStatus != "已更新职位处理状态" &&
                !oldStatus.StartsWith("已屏蔽公司：", StringComparison.Ordinal) && !oldStatus.StartsWith("已解除公司屏蔽：", StringComparison.Ordinal)) return oldStatus;
            if (_store.Data.SyncPaused) return "采集已暂停，请查看主机。";
            return _store.Data.LastSyncUtc.HasValue ? "上次采集已完成。" : "等待主机首次采集。";
        }

        private LanReply WriteLanSettings(string etag, byte[] body)
        {
            if (_isSyncing) return LanReply.Error(409, "主机正在采集，请在采集结束后修改搜索设置。");
            if (String.IsNullOrEmpty(etag)) return LanReply.Error(428, "请先读取搜索设置后再保存。");
            if (etag != SettingsETag())
                return LanReply.Error(409, "搜索设置已在其他设备修改。请重新载入后再保存。");
            if (!LanSettings.AreEqual(_desktopSettingsBaseline, ReadSettingsFromFields()))
                return LanReply.Error(409, "主机有未保存的搜索设置，请在主机保存后重试。");

            LanSettings input = ReadLanBody<LanSettings>(body);
            if (input == null) return LanReply.Error(400, "请提供完整的搜索设置。");
            UserSettings settings = input.ToUserSettings();
            string validation = NormalizeAndValidateSettings(settings);
            if (validation != null) return LanReply.Error(400, validation);
            try { SaveSettings(settings); }
            catch (Exception ex)
            {
                SetStatus("保存搜索设置失败：" + ex.Message, false);
                return LanReply.Error(500, "主机保存搜索设置失败，原设置已保留。");
            }
            PopulateSettings();
            SetStatus("搜索设置已保存，现有结果已按新条件重新筛选", false);
            return LanReply.Saved(SettingsETag());
        }

        private LanReply WriteLanDisposition(byte[] body)
        {
            LanDisposition input = ReadLanBody<LanDisposition>(body);
            if (input == null || (input.Disposition != "reviewed" && input.Disposition != "contacted" &&
                input.Disposition != "skipped" && input.Disposition != "none"))
                return LanReply.Error(400, "未知的岗位处理状态。");

            DateTime nowUtc = DateTime.UtcNow;
            if (_activityViewsDate != JobRules.GetChinaDate(nowUtc)) RefreshActivityViews(nowUtc);
            List<DisplayEntry> entries = GetLanEntries(input.View, nowUtc);
            if (entries == null) return LanReply.Error(400, "未知的岗位分类。");
            DisplayEntry entry = FindLanEntry(entries, input.Key);
            if (entry == null) return LanReply.Error(404, "此岗位已从当前分类移出，请刷新列表。");
            try { SaveDisposition(entry, input.Disposition); }
            catch (Exception ex)
            {
                if (!_isSyncing) SetStatus("本地保存失败：" + ex.Message, false);
                return LanReply.Error(500, "主机保存处理状态失败，原状态已保留。");
            }
            return LanReply.Saved();
        }

        private void InvalidateLanViews()
        {
            _unfilteredLanEntries.Clear();
            _lanJobsRevision++;
        }

        private List<DisplayEntry> GetLanEntries(string view, DateTime nowUtc)
        {
            if (String.IsNullOrEmpty(view)) return null;
            if (view == "excluded") view = "exclude";
            List<DisplayEntry> entries;
            if (!_visibleEntries.TryGetValue(view, out entries)) return null;
            if (_recruiterActivityFilter == RecruiterActivityFilter.Any || !HasRecruiterActivityFilter(view)) return entries;
            if (!_unfilteredLanEntries.TryGetValue(view, out entries))
            {
                entries = BuildDisplayEntries(view, nowUtc, BuildCanonicalFirstSeenDates(), RecruiterActivityFilter.Any);
                _unfilteredLanEntries.Add(view, entries);
            }
            return entries;
        }

        private static DisplayEntry FindLanEntry(List<DisplayEntry> entries, string key)
        {
            if (String.IsNullOrWhiteSpace(key)) return null;
            return entries.FirstOrDefault(entry => entry.Members.Any(job =>
                String.Equals(JobRules.GetStableKey(job), key, StringComparison.OrdinalIgnoreCase)));
        }

        private static T BuildLanJob<T>(T item, DisplayEntry entry) where T : LanJobItem
        {
            item.Key = JobRules.GetStableKey(entry.Primary);
            item.Title = entry.TitleText;
            item.Company = entry.CompanyText;
            item.Salary = entry.SalaryDisplay;
            item.Location = entry.LocationDisplay;
            item.Hiring = entry.HiringCheckDisplay;
            item.Disposition = entry.Primary.Disposition ?? "none";
            item.DuplicateCount = entry.Members.Count;
            return item;
        }

        private static string SafeBossUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || !String.IsNullOrEmpty(uri.UserInfo) ||
                !uri.IsDefaultPort || !IsBossHost(uri.Host)) return String.Empty;
            if (uri.Scheme == Uri.UriSchemeHttp) return new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri.AbsoluteUri;
            if (uri.Scheme != Uri.UriSchemeHttps) return String.Empty;
            return uri.AbsoluteUri;
        }

        private static T ReadLanBody<T>(byte[] bytes) where T : class
        {
            try
            {
                using (MemoryStream stream = new MemoryStream(bytes))
                    return new DataContractJsonSerializer(typeof(T)).ReadObject(stream) as T;
            }
            catch (SerializationException) { return null; }
            catch (XmlException) { return null; }
        }

        private sealed class LanBinding
        {
            private readonly string _name;
            private readonly byte[] _addressBytes;
            private readonly byte[] _mask;
            public IPAddress Address { get; private set; }
            public bool IsLocalhost { get { return Address == null; } }
            public string Prefix { get { return "http://" + (IsLocalhost ? "localhost" : Address.ToString()) + ":" + LanWorkbenchServer.Port + "/"; } }

            public LanBinding(string name, IPAddress address, IPAddress mask)
            {
                _name = name;
                Address = address;
                _addressBytes = address == null ? null : address.GetAddressBytes();
                _mask = mask == null ? null : mask.GetAddressBytes();
            }

            public bool Allows(IPAddress client)
            {
                if (client.IsIPv4MappedToIPv6) client = client.MapToIPv4();
                if (IsLocalhost) return IPAddress.IsLoopback(client);
                if (client.AddressFamily != AddressFamily.InterNetwork) return false;
                byte[] bytes = client.GetAddressBytes();
                for (int i = 0; i < _mask.Length; i++)
                    if ((bytes[i] & _mask[i]) != (_addressBytes[i] & _mask[i])) return false;
                return true;
            }

            public override string ToString() { return _name + " (" + (IsLocalhost ? "localhost" : Address.ToString()) + ")"; }
        }

        [DataContract]
        private sealed class LanState
        {
            [DataMember(Name = "lastSyncUtc")] public string LastSyncUtc { get; set; }
            [DataMember(Name = "status")] public string Status { get; set; }
            [DataMember(Name = "collecting")] public bool Collecting { get; set; }
            [DataMember(Name = "syncPaused")] public bool SyncPaused { get; set; }
            [DataMember(Name = "revision")] public string Revision { get; set; }
        }

        [DataContract]
        private sealed class LanJobs
        {
            [DataMember(Name = "items")] public LanJobItem[] Items { get; set; }
            [DataMember(Name = "total")] public int Total { get; set; }
            [DataMember(Name = "offset")] public int Offset { get; set; }
        }

        [DataContract]
        private class LanJobItem
        {
            [DataMember(Name = "key")] public string Key { get; set; }
            [DataMember(Name = "title")] public string Title { get; set; }
            [DataMember(Name = "company")] public string Company { get; set; }
            [DataMember(Name = "salary")] public string Salary { get; set; }
            [DataMember(Name = "location")] public string Location { get; set; }
            [DataMember(Name = "hiring")] public string Hiring { get; set; }
            [DataMember(Name = "disposition")] public string Disposition { get; set; }
            [DataMember(Name = "duplicateCount")] public int DuplicateCount { get; set; }
        }

        [DataContract]
        private sealed class LanJobDetail : LanJobItem
        {
            [DataMember(Name = "description")] public string Description { get; set; }
            [DataMember(Name = "evidence")] public string[] Evidence { get; set; }
            [DataMember(Name = "url")] public string Url { get; set; }
        }

        [DataContract]
        private sealed class LanDisposition
        {
            [DataMember(Name = "key", IsRequired = true)] public string Key { get; set; }
            [DataMember(Name = "view", IsRequired = true)] public string View { get; set; }
            [DataMember(Name = "disposition", IsRequired = true)] public string Disposition { get; set; }
        }
    }
}
