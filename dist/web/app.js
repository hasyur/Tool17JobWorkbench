(() => {
    "use strict";

    const views = {
        today: ["今日可聊", "今天暂无新发现且符合条件的可聊岗位。"],
        recommend: ["推荐", "暂无符合当前筛选条件的未处理岗位。"],
        review: ["待核实", "暂无需要补充或复查信息的未处理岗位。"],
        excluded: ["已排除", "暂无被当前筛选条件排除的岗位。"],
        offline: ["已下线", "暂无已确认下线的岗位。"],
        reviewed: ["已复核", "暂无标记为已复核的岗位。"],
        contacted: ["已联系", "暂无标记为已联系的岗位。"],
        skipped: ["已跳过", "暂无标记为已跳过的岗位。"]
    };
    const dispositions = {
        reviewed: "已复核",
        contacted: "已联系",
        skipped: "已跳过"
    };
    const pageSize = 30;
    const tokenKey = "tool17-lan-token";
    const clock = new Intl.DateTimeFormat("zh-CN", {
        dateStyle: "medium", timeStyle: "short", timeZone: "Asia/Shanghai"
    });

    const byId = id => document.getElementById(id);
    const panel = byId("jobs-panel");
    const settingsPanel = byId("settings-panel");
    const workspace = document.querySelector(".workspace");
    const mobile = window.matchMedia("(max-width: 690px)");
    const jobList = byId("job-list");
    const detail = byId("detail-content");
    const viewButtons = document.querySelectorAll("[data-view]");
    const jobNotice = byId("job-notice");
    const settingsNotice = byId("settings-notice");
    const form = byId("settings-form");
    const fields = [
        "searchTerms", "city", "cityCode", "salaryMinK", "salaryMaxK", "experienceFilters",
        "blockedCompanies", "excludedTitleTerms", "descriptionKeywords", "autoSync", "syncIntervalHours"
    ];
    const lineFields = new Set(["searchTerms", "blockedCompanies", "excludedTitleTerms", "descriptionKeywords"]);
    const numberFields = new Set(["salaryMinK", "salaryMaxK", "syncIntervalHours"]);
    const experienceOptions = Array.from(form.elements.namedItem("experienceFilters"));

    let token;
    let section = "jobs";
    let view = "today";
    let handledView = "reviewed";
    let selectedKey = "";
    let offset = 0;
    let list = null;
    let jobDetail = null;
    let listRequest;
    let detailRequest;
    let statePending = false;
    let hostState = null;
    let renderedRevision;
    let statusRefreshNeeded = false;
    let savingDisposition = false;
    const returnViews = new Map();

    let settingsBase;
    let settingsTag;
    let settingsPending = false;

    function element(tag, className, value) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (value != null) node.textContent = value;
        return node;
    }

    function notice(node, message = "", warning = false) {
        node.textContent = message;
        node.dataset.tone = warning ? "warning" : "normal";
        node.hidden = !message;
    }

    function setPressed(button, pressed) {
        button.setAttribute("aria-pressed", String(pressed));
    }

    function setAccess(message) {
        token = "";
        try { sessionStorage.removeItem(tokenKey); } catch { /* Storage may be disabled. */ }
        document.querySelector(".main-nav").hidden = true;
        byId("connection").hidden = true;
        panel.hidden = true;
        settingsPanel.hidden = true;
        byId("access").hidden = false;
        listRequest?.abort();
        jobList.replaceChildren();
        clearDetail();
        list = null;
        form.reset();
        settingsBase = undefined;
        settingsTag = undefined;
        if (message) byId("access-message").textContent = message;
    }

    function readToken() {
        const fragment = location.hash.slice(1);
        if (fragment) history.replaceState(null, "", location.pathname + location.search);
        try {
            if (!fragment) return sessionStorage.getItem(tokenKey) || "";
            sessionStorage.setItem(tokenKey, fragment);
        } catch { /* The current page still works if storage is disabled. */ }
        return fragment;
    }

    async function request(path, { method = "GET", body, signal, etag } = {}) {
        const headers = { Authorization: "Bearer " + token };
        if (body) headers["Content-Type"] = "application/json";
        if (etag) headers["If-Match"] = etag;
        const controller = new AbortController();
        const cancel = () => controller.abort();
        if (signal?.aborted) cancel();
        signal?.addEventListener("abort", cancel, { once: true });
        const timeout = setTimeout(cancel, 25000);
        try {
            let response;
            try {
                response = await fetch(path, {
                    method, headers, body: body && JSON.stringify(body), signal: controller.signal,
                    cache: "no-store", credentials: "omit", redirect: "error"
                });
            } catch {
                throw new Error("无法连接采集主机，请检查主机与网络后重试。");
            }
            if (response.status === 401 || response.status === 403) {
                setAccess("此授权链接已失效或不可用。请在 Windows 采集端重新复制完整链接并打开。");
            }

            const data = await response.json().catch(() => null);
            if (!response.ok || !data) {
                const error = new Error(data?.error || "暂时无法读取采集主机，请稍后重试。");
                error.status = response.status;
                throw error;
            }
            return { data, etag: response.headers.get("ETag") };
        } finally {
            clearTimeout(timeout);
            signal?.removeEventListener("abort", cancel);
        }
    }

    function jobPath(key, overview) {
        return "/api/job?" + new URLSearchParams({ key, view: overview });
    }

    function updateHost(state, disconnected = false) {
        const source = document.querySelector(".source-status");
        const status = state?.status || "";
        const paused = state?.syncPaused || !state?.lastSyncUtc && /登录|验证/.test(status);
        const failed = /失败|本轮更新已停止/.test(status);
        const needsHost = paused || !state?.lastSyncUtc;
        const time = byId("last-sync");
        const date = state?.lastSyncUtc && new Date(state.lastSyncUtc);
        time.textContent = date && !Number.isNaN(date.valueOf()) ? clock.format(date) : "暂无";
        if (date && !Number.isNaN(date.valueOf())) time.dateTime = date.toISOString();
        else time.removeAttribute("datetime");

        source.dataset.tone = disconnected || paused || failed ? "warning" : "normal";
        byId("host-status").textContent = disconnected ? "采集主机连接失败"
            : state.collecting ? "正在采集 BOSS 职位"
            : paused ? "采集需在主机处理"
            : failed ? "上次采集未完成"
            : "采集主机在线";
        byId("host-note").textContent = disconnected ? "请确认 Windows 采集端仍在运行，且设备可以访问采集主机。" : status;
        byId("host-action").hidden = disconnected || state.collecting || !needsHost;
    }

    async function refreshState(force = false) {
        if (!token) return;
        if (statePending) {
            statusRefreshNeeded ||= force;
            return;
        }
        statePending = true;
        byId("refresh").disabled = true;
        try {
            const { data } = await request("/api/state");
            hostState = data;
            updateHost(data);
            if (section === "jobs" && (force || !list || renderedRevision !== data.revision)) {
                await loadJobs({ refreshDetail: true });
            }
        } catch {
            if (token) {
                updateHost(hostState, true);
                if (!list) jobList.replaceChildren(element("p", "empty", "暂时无法读取岗位，恢复连接后会自动刷新。"));
            }
        } finally {
            statePending = false;
            byId("refresh").disabled = false;
            if (statusRefreshNeeded) {
                statusRefreshNeeded = false;
                void refreshState(true);
            }
        }
    }

    function renderTabs() {
        const handled = Boolean(dispositions[view]);
        setPressed(byId("show-handled"), handled);
        byId("handled-tabs").hidden = !handled;
        viewButtons.forEach(button => setPressed(button, button.dataset.view === view));
    }

    function selectSection(next) {
        if (next === section) return;
        section = next;
        panel.hidden = next !== "jobs";
        settingsPanel.hidden = next !== "settings";
        setPressed(byId("show-jobs"), next === "jobs");
        setPressed(byId("show-settings"), next === "settings");
        if (next === "settings") void loadSettings();
        else void refreshState(true);
    }

    function clearDetail(text = "请选择一个岗位查看详情。") {
        detailRequest?.abort();
        jobDetail = null;
        detail.replaceChildren(element("p", "empty", text));
    }

    function changePage(nextView, nextOffset = 0, key = "", keepMobileDetail = false) {
        view = nextView;
        if (dispositions[view]) handledView = view;
        offset = nextOffset;
        selectedKey = key;
        list = null;
        if (!keepMobileDetail) workspace.removeAttribute("data-mobile-detail");
        renderTabs();
        byId("list-heading").textContent = views[view][0];
        byId("pagination").hidden = true;
        jobList.replaceChildren(element("p", "empty", "正在读取岗位…"));
        clearDetail(key ? "正在读取岗位详情…" : undefined);
        return loadJobs({ focusDetail: keepMobileDetail });
    }

    function updateSelection() {
        const visibleKey = jobDetail?.view === view ? jobDetail.job.key : selectedKey;
        jobList.querySelectorAll("[data-key]").forEach(row => {
            setPressed(row, row.dataset.key === visibleKey);
        });
    }

    function renderList(page) {
        const [label, emptyText] = views[view];
        byId("list-heading").textContent = label + " · " + page.total + " 个岗位";
        const sameItems = list && JSON.stringify(list.items) === JSON.stringify(page.items);
        if (!sameItems) {
            const focusedKey = document.activeElement?.dataset.key;
            const scroll = jobList.scrollTop;
            const rows = page.items.map(job => {
                const row = element("button", "job-row");
                row.type = "button";
                row.dataset.key = job.key;
                const top = element("span", "job-row-title");
                top.append(element("strong", "", job.title || "未命名岗位"));
                if (job.salary) top.append(element("span", "salary", job.salary));
                const summary = [job.company, job.location, dispositions[job.disposition]].filter(Boolean).join(" · ");
                row.append(top);
                if (summary) row.append(element("span", "subtle", summary));
                return row;
            });
            jobList.replaceChildren(...(rows.length ? rows : [element("p", "empty", emptyText)]));
            jobList.scrollTop = scroll;
            if (focusedKey) rows.find(row => row.dataset.key === focusedKey)?.focus({ preventScroll: true });
        }
        list = page;
        updateSelection();
        const pageNumber = Math.floor(offset / pageSize) + 1;
        const pageCount = Math.ceil(page.total / pageSize);
        byId("pagination").hidden = pageCount <= 1;
        byId("previous-page").disabled = offset === 0;
        byId("next-page").disabled = pageNumber >= pageCount;
        byId("page-label").textContent = "第 " + pageNumber + " / " + pageCount + " 页";
    }

    async function loadJobs({ refreshDetail = false, focusDetail = false } = {}) {
        if (!token) return;
        listRequest?.abort();
        const controller = new AbortController();
        listRequest = controller;
        const revision = hostState?.revision;
        try {
            const { data } = await request("/api/jobs?" + new URLSearchParams({ view, offset }), {
                signal: controller.signal
            });
            if (controller.signal.aborted || !token) return;
            if (offset > 0 && !data.items.length && offset >= data.total) {
                offset = Math.max(0, Math.ceil(data.total / pageSize) - 1) * pageSize;
                return loadJobs({ refreshDetail, focusDetail });
            }

            if (!selectedKey && data.items.length) selectedKey = data.items[0].key;
            renderList(data);
            renderedRevision = revision;
            if (selectedKey && (refreshDetail || !jobDetail)) {
                await loadDetail({ focus: focusDetail });
            } else if (!selectedKey) {
                clearDetail(views[view][1]);
            }
        } catch (error) {
            if (controller.signal.aborted || !token) return;
            if (!list) jobList.replaceChildren(element("p", "empty", "暂时无法读取这个分类。"));
            notice(jobNotice, error.message, true);
        }
    }

    function bossLink(url) {
        try {
            const parsed = new URL(url);
            if (parsed.protocol === "https:" && !parsed.username && !parsed.password && !parsed.port &&
                (parsed.hostname === "zhipin.com" || parsed.hostname.endsWith(".zhipin.com"))) {
                return parsed.href;
            }
        } catch { /* Some older records have no usable link. */ }
        return "";
    }

    function renderDetail(job, overview) {
        const focusedAction = document.activeElement?.dataset.disposition;
        const title = element("h2", "", job.title || "未命名岗位");
        title.tabIndex = -1;
        const company = element("div");
        company.append(title);
        const summary = [job.company, job.location].filter(Boolean).join(" · ");
        if (summary) company.append(element("p", "subtle detail-company", summary));
        const top = element("header", "detail-top");
        top.append(company);
        if (job.salary) top.append(element("span", "salary", job.salary));

        const verification = element("div", "verification");
        const hiring = job.hiring || "待核验";
        const tone = hiring.startsWith("在招") ? "stamp" : "stamp warning";
        verification.append(element("span", tone, hiring));
        if (dispositions[job.disposition]) verification.append(element("strong", "", dispositions[job.disposition]));
        if (job.duplicateCount > 1) verification.append(element("span", "subtle", "同岗 " + job.duplicateCount + " 条记录"));

        const evidence = element("section", "detail-section");
        evidence.append(element("h3", "", "筛选依据"));
        if (job.evidence?.length) {
            const reasons = element("ul");
            reasons.append(...job.evidence.map(reason => element("li", "", reason)));
            evidence.append(reasons);
        } else {
            evidence.append(element("p", "", "暂无已记录的筛选依据。"));
        }
        const description = element("section", "detail-section");
        description.append(element("h3", "", "职位描述"), element("p", "description", job.description || "暂未读取到职位描述。"));

        const actions = element("div", "actions");
        const url = bossLink(job.url);
        if (url) {
            const link = element("a", "link-button", "打开 BOSS 原链接");
            link.href = url;
            link.target = "_blank";
            link.rel = "noopener noreferrer";
            actions.append(link);
        }
        const choices = dispositions[job.disposition]
            ? [["none", "撤销处理"]]
            : [["contacted", "标记已联系"], ["reviewed", "标记已复核"], ["skipped", "跳过"]];
        for (const [value, label] of choices) {
            const button = element("button", value === "contacted" ? "primary" : "outlined", label);
            button.type = "button";
            button.dataset.disposition = value;
            button.disabled = savingDisposition;
            actions.append(button);
        }

        detail.replaceChildren(top, verification);
        if (overview === "all") {
            detail.append(element("p", "subtle", "状态已变动，此岗位已移出当前分类。"));
        }
        detail.append(evidence, description, actions);
        if (focusedAction) actions.querySelector('[data-disposition="' + focusedAction + '"]')?.focus({ preventScroll: true });
    }

    async function loadDetail({ focus = false } = {}) {
        detailRequest?.abort();
        const controller = new AbortController();
        detailRequest = controller;
        const key = selectedKey;
        let overview = view;
        try {
            let result;
            try {
                result = await request(jobPath(key, overview), { signal: controller.signal });
            } catch (error) {
                if (error.status !== 404) throw error;
                overview = "all";
                result = await request(jobPath(key, overview), { signal: controller.signal });
            }
            if (controller.signal.aborted || !token) return;
            const job = result.data;
            if (!jobDetail || jobDetail.view !== overview || JSON.stringify(jobDetail.job) !== JSON.stringify(job)) {
                jobDetail = { job, view: overview };
                renderDetail(job, overview);
                updateSelection();
            }
            if (focus && mobile.matches) detail.querySelector("h2")?.focus();
        } catch (error) {
            if (controller.signal.aborted || !token) return;
            if (error.status === 404 || !jobDetail) {
                detail.replaceChildren(element("p", "empty", error.status === 404 ? "此岗位目前无法找到，可返回列表选择其他岗位。" : error.message));
                jobDetail = null;
            } else {
                notice(jobNotice, "职位详情刷新失败。当前显示上次读取的内容。", true);
            }
        }
    }

    async function findReturnView(key) {
        const preferred = returnViews.get(key);
        const choices = new Set([preferred, "today", "recommend", "review", "excluded", "offline"]);
        choices.delete(undefined);
        for (const candidate of choices) {
            try {
                await request(jobPath(key, candidate));
                return candidate;
            } catch (error) {
                if (error.status !== 404) break;
            }
        }
        return "recommend";
    }

    async function saveDisposition(disposition) {
        if (!jobDetail || savingDisposition) return;
        const source = jobDetail;
        const sourceView = view;
        const key = selectedKey;
        savingDisposition = true;
        detail.querySelectorAll("[data-disposition]").forEach(button => { button.disabled = true; });
        notice(jobNotice, "正在保存岗位处理状态…");
        try {
            await request("/api/disposition", {
                method: "POST", body: { key, view: source.view, disposition }
            });
            const next = disposition === "none" ? await findReturnView(key) : disposition;
            if (!token) return;
            if (disposition === "none") returnViews.delete(key);
            else if (!dispositions[sourceView]) returnViews.set(key, sourceView);
            const status = disposition === "none" ? "已撤销处理" : dispositions[disposition];
            notice(jobNotice, (source.job.title || "岗位") + " · " + status + "，各设备可见。");
            if (selectedKey === key && view === sourceView) {
                await changePage(next, 0, key, workspace.hasAttribute("data-mobile-detail"));
                if (!mobile.matches && section === "jobs") detail.querySelector("h2")?.focus({ preventScroll: true });
            }
            void refreshState(true);
        } catch (error) {
            if (!token) return;
            notice(jobNotice, error.message, true);
            if (error.status === 404) void refreshState(true);
        } finally {
            savingDisposition = false;
            detail.querySelectorAll("[data-disposition]").forEach(button => { button.disabled = false; });
        }
    }

    function formValues() {
        return Object.fromEntries(fields.map(name => {
            const input = form.elements.namedItem(name);
            if (name === "experienceFilters") {
                return [name, experienceOptions.filter(box => box.checked).map(box => box.value)];
            }
            return [name, name === "autoSync" ? input.checked : input.value];
        }));
    }

    function assignField(name, value) {
        const input = form.elements.namedItem(name);
        if (name === "experienceFilters") {
            experienceOptions.forEach(box => { box.checked = value.includes(box.value); });
        } else if (name === "autoSync") {
            input.checked = value;
        } else {
            input.value = value;
        }
    }

    function settingsFields(settings) {
        return Object.fromEntries(fields.map(name => {
            if (lineFields.has(name)) return [name, (settings[name] || []).join("\n")];
            if (name === "experienceFilters") {
                return [name, experienceOptions.filter(box => settings[name]?.includes(box.value)).map(box => box.value)];
            }
            return [name, numberFields.has(name) ? String(settings[name] ?? "") : settings[name] ?? ""];
        }));
    }

    function editedFields(values) {
        if (!settingsBase) return [];
        return fields.filter(name => JSON.stringify(values[name]) !== JSON.stringify(settingsBase[name]));
    }

    function setSettingsPending(pending) {
        settingsPending = pending;
        byId("reload-settings").disabled = pending;
        byId("save-settings").disabled = pending;
        byId("discard-settings").disabled = pending;
    }

    async function loadSettings(explicit = false) {
        if (!token || settingsPending) return;
        setSettingsPending(true);
        notice(settingsNotice, "正在读取搜索设置…");
        try {
            const result = await request("/api/settings");
            if (!token) return;
            if (!result.etag) throw new Error("采集端未提供设置版本，请刷新工作台后重试。");
            const draft = formValues();
            const edited = editedFields(draft);
            settingsBase = settingsFields(result.data);
            settingsTag = result.etag;
            fields.forEach(name => assignField(name, edited.includes(name) ? draft[name] : settingsBase[name]));
            form.hidden = false;
            notice(settingsNotice, edited.length
                ? "已读取最新设置，保留了你编辑过的字段。核对后可保存。"
                : explicit ? "已读取最新设置。" : "");
        } catch (error) {
            if (token) notice(settingsNotice, error.message, true);
        } finally {
            setSettingsPending(false);
        }
    }

    function settingsPayload(values) {
        return Object.fromEntries(fields.map(name => {
            if (lineFields.has(name)) return [name, values[name].split(/\r?\n/).map(line => line.trim()).filter(Boolean)];
            if (numberFields.has(name)) return [name, Number(values[name])];
            if (typeof values[name] === "string") return [name, values[name].trim()];
            return [name, values[name]];
        }));
    }

    async function saveSettings(event) {
        event.preventDefault();
        if (!settingsTag || settingsPending) return;
        const submitted = formValues();
        const body = settingsPayload(submitted);
        if (!body.searchTerms.length || !body.city || !body.cityCode) {
            notice(settingsNotice, "请填写至少一个搜索方向、目标城市和 BOSS 城市代码。", true);
            return;
        }
        if (body.salaryMinK > body.salaryMaxK) {
            notice(settingsNotice, "月薪下限不能高于上限。", true);
            return;
        }

        setSettingsPending(true);
        notice(settingsNotice, "正在保存设置…");
        try {
            const result = await request("/api/settings", { method: "POST", body, etag: settingsTag });
            settingsBase = submitted;
            settingsTag = result.etag;
            notice(settingsNotice, "搜索设置已保存，现有岗位已按新条件重筛。");
            void refreshState(true);
        } catch (error) {
            if (!token) return;
            const recovery = error.status === 409 ? " 你的修改已保留。" : "";
            notice(settingsNotice, error.message + recovery, true);
        } finally {
            setSettingsPending(false);
        }
    }

    function chooseJob(key) {
        if (!list?.items.some(job => job.key === key)) return;
        if (key !== selectedKey) clearDetail("正在读取岗位详情…");
        selectedKey = key;
        updateSelection();
        workspace.setAttribute("data-mobile-detail", "");
        void loadDetail({ focus: true });
    }

    byId("show-jobs").addEventListener("click", () => selectSection("jobs"));
    byId("show-settings").addEventListener("click", () => selectSection("settings"));
    byId("refresh").addEventListener("click", () => void refreshState(true));
    viewButtons.forEach(button => button.addEventListener("click", () => {
        if (view !== button.dataset.view) {
            notice(jobNotice);
            void changePage(button.dataset.view);
        } else {
            workspace.removeAttribute("data-mobile-detail");
        }
    }));
    byId("show-handled").addEventListener("click", () => {
        if (!dispositions[view]) {
            notice(jobNotice);
            void changePage(handledView);
        } else {
            workspace.removeAttribute("data-mobile-detail");
        }
    });
    jobList.addEventListener("click", event => {
        const row = event.target.closest("[data-key]");
        if (row) chooseJob(row.dataset.key);
    });
    detail.addEventListener("click", event => {
        const button = event.target.closest("[data-disposition]");
        if (button) void saveDisposition(button.dataset.disposition);
    });
    byId("back").addEventListener("click", () => {
        workspace.removeAttribute("data-mobile-detail");
        const row = jobList.querySelector('[aria-pressed="true"]');
        (row || byId("list-heading")).focus();
    });
    function turnPage(nextOffset) {
        void changePage(view, nextOffset);
        byId("list-heading").focus();
    }

    byId("previous-page").addEventListener("click", () => turnPage(Math.max(0, offset - pageSize)));
    byId("next-page").addEventListener("click", () => turnPage(offset + pageSize));
    byId("reload-settings").addEventListener("click", () => void loadSettings(true));
    byId("discard-settings").addEventListener("click", () => {
        if (!settingsBase) return;
        fields.forEach(name => assignField(name, settingsBase[name]));
        notice(settingsNotice, "已撤销未保存的修改。");
    });
    form.addEventListener("submit", saveSettings);
    document.addEventListener("visibilitychange", () => {
        if (!document.hidden) void refreshState();
    });
    window.addEventListener("hashchange", () => {
        if (location.hash) location.reload();
    });

    token = readToken();
    if (token) {
        byId("access").hidden = true;
        document.querySelector(".main-nav").hidden = false;
        byId("connection").hidden = false;
        panel.hidden = false;
        jobList.replaceChildren(element("p", "empty", "正在读取岗位…"));
        clearDetail();
        void refreshState();
        window.setInterval(() => {
            if (!document.hidden) void refreshState();
        }, 12000);
    }
})();
