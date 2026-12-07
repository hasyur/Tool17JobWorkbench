const fs = require("fs");
const path = require("path");
const vm = require("vm");

const collectorSource = fs.readFileSync(path.join(__dirname, "..", "src", "BossCollector.js"), "utf8");
let passed = 0;

function assert(condition, message) {
    if (!condition) throw new Error(message);
}

function node(text, options) {
    options = options || {};
    const attributes = Object.assign({}, options.attributes || {});
    const queries = options.queries || {};
    const element = {
        nodeType: 1,
        innerText: text || "",
        textContent: text || "",
        className: options.className || "",
        parentElement: options.parentElement || null,
        disabled: !!options.disabled,
        href: attributes.href || "",
        getAttribute(name) { return Object.prototype.hasOwnProperty.call(attributes, name) ? attributes[name] : null; },
        getBoundingClientRect() { return options.visible === false ? { width: 0, height: 0 } : { width: 40, height: 20 }; },
        querySelector(selector) { const items = this.querySelectorAll(selector); return items.length ? items[0] : null; },
        querySelectorAll(selector) { return queries[selector] || []; },
        click() { if (options.onClick) options.onClick(); }
    };
    return element;
}

function makeCard(id, companyName, bossName, activity) {
    const link = node("职位", { attributes: { href: "/job_detail/" + id + ".html" } });
    const fields = {
        "a[href*='/job_detail/']": [link],
        ".job-name": [node("Agent应用开发工程师")],
        ".job-salary": [node("8-12K")],
        ".company-name": companyName ? [node(companyName)] : [],
        ".boss-name": bossName ? [node(bossName)] : [],
        ".company-location": [node("厦门·湖里区")],
        ".job-info": [node("1-3年 本科")],
        ".job-card-footer .time": [node("今天")],
        ".boss-active-time, .boss-online-tag": activity ? [activity] : [],
        ".tag-list,.job-card-footer,.job-labels,.job-tags": [node("AI应用开发")]
    };
    return node("Agent应用开发工程师 8-12K 厦门·湖里区", { queries: fields });
}

function makeContext(state) {
    const location = { href: state.href };
    Object.defineProperty(location, "pathname", { get() { return new URL(location.href).pathname; } });
    const body = node(state.bodyText || "", { queries: state.bodyQueries || {} });
    const document = {
        body,
        scrollingElement: state.scrollingElement,
        title: state.title || "",
        readyState: "complete",
        querySelectorAll(selector) {
            if (selector === ".job-card-box") return state.cards || [];
            if (selector === "a") return state.anchors || [];
            if (state.documentQueries && state.documentQueries[selector]) return state.documentQueries[selector];
            return [];
        },
        querySelector(selector) {
            if (state.documentSingle && Object.prototype.hasOwnProperty.call(state.documentSingle, selector)) return state.documentSingle[selector];
            const values = this.querySelectorAll(selector);
            return values.length ? values[0] : null;
        }
    };
    const window = {
        location,
        Tool17Collector: {},
        getComputedStyle(element) { return { display: "block", visibility: "visible", overflowY: element.overflowY || "visible" }; }
    };
    const context = { window, document, location, URL, console };
    vm.runInNewContext(collectorSource, context, { filename: "BossCollector.js" });
    return { context, state, location, document, window };
}

function run(name, action) {
    try {
        action();
        passed++;
        process.stdout.write("PASS " + name + "\n");
    } catch (error) {
        process.stderr.write("FAIL " + name + " | " + error.message + "\n");
        process.exitCode = 1;
    }
}

run("visible search pagination anchor returns same-query next URL", function () {
    const next = node("下一页", { attributes: { href: "?city=101230200&query=AI&page=2", rel: "next" } });
    const current = node("当前", { attributes: { href: "?city=101230200&query=AI&page=1" } });
    const app = makeContext({
        href: "https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI&page=1",
        cards: [makeCard("one", "厦门星河有限公司", "招聘者张先生")],
        anchors: [next],
        documentQueries: { "a[rel='next']": [next] }
    });
    const result = app.context.window.Tool17Collector.readPage();
    assert(result.state === "ok" && result.jobs.length === 1, "expected one captured job card");
    assert(result.nextPageUrl === "https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI&page=2", "expected the visible next link");
    assert(result.jobs[0].company === "厦门星河有限公司", "company-name must take priority over the hiring contact name");
});

run("recruiter labels on cards stay separate from the job date and from other cards", function () {
    const app = makeContext({
        href: "https://www.zhipin.com/web/geek/jobs?query=AI",
        bodyText: "今日活跃",
        cards: [
            makeCard("explicit", "厦门示例科技", "李女士", node("3 日内活跃")),
            makeCard("hidden", "厦门示例公司", "张女士", node("刚刚活跃", { visible: false })),
            makeCard("missing", "厦门示例公司", "赵先生")
        ]
    });
    const jobs = app.window.Tool17Collector.readPage().jobs;
    assert(jobs[0].recruiterActivityText === "3 日内活跃", "the original displayed activity label must be preserved");
    assert(jobs[0].publishDateText === "今天", "job time must keep its own field");
    assert(jobs[1].recruiterActivityText === "" && jobs[2].recruiterActivityText === "", "hidden labels and whole-page text provide no activity evidence");
});

run("detail activity is taken from the target recruiter block", function () {
    const card = node("", { className: "job-card-wrapper" });
    const unrelated = node("今日活跃", { parentElement: card });
    const labels = ".job-boss-info .boss-active-time, .boss-info .boss-active-time, " +
        ".job-boss-info .boss-online-tag, .boss-info .boss-online-tag";
    const app = makeContext({
        href: "https://www.zhipin.com/job_detail/target.html",
        bodyText: "今日活跃 本周活跃",
        documentSingle: {
            ".job-detail": node("今日活跃"),
            ".job-banner .name h1": node("Agent 应用开发工程师"),
            "time": node("今日活跃")
        },
        documentQueries: {
            [labels]: [unrelated],
            ".job-boss-info, .boss-info": [node("李女士 · 招聘经理", {
                queries: { "span": [node("今日活跃是项目统计指标"), node("本周活跃")] }
            })]
        }
    });
    const readActivity = () => app.window.Tool17Collector.readPage().jobs[0].recruiterActivityText;
    assert(readActivity() === "本周活跃", "a complete visible fallback label in the target recruiter block is accepted");
    app.state.documentQueries[".job-boss-info, .boss-info"] = [];
    assert(readActivity() === "", "other cards, job time and job description provide no recruiter activity evidence");
    app.state.documentQueries[labels].push(node("在线"));
    assert(readActivity() === "在线", "the visible status node takes priority when available");
});

run("scrolling advances the job list viewport and exposes cards loaded at the bottom", function () {
    const loadingSelector = ".job-list-loading, .loading-more, .infinite-scroll-loading, " +
        ".job-list-box .loading, .job-list-wrapper .loading, .job-list-container .loading, " +
        ".job-list-box[aria-busy='true'], .job-list-wrapper[aria-busy='true'], .job-list-container[aria-busy='true']";
    const initial = makeCard("initial", "厦门示例科技", "李女士");
    const later = makeCard("scrolled", "厦门续页科技", "陈先生");
    const state = {
        href: "https://www.zhipin.com/web/geek/jobs?query=AI",
        cards: [initial],
        documentQueries: {},
        scrollingElement: { scrollTop: 0, clientHeight: 140, scrollHeight: 300, scrollTo({ top }) { this.scrollTop = top; } }
    };
    const list = {
        parentElement: state.scrollingElement,
        overflowY: "auto",
        scrollTop: 0,
        clientHeight: 100,
        scrollHeight: 220,
        scrollTo({ top }) {
            this.scrollTop = top;
            if (top === this.scrollHeight - this.clientHeight) state.documentQueries[loadingSelector] = [node("加载中")];
        }
    };
    initial.parentElement = list;
    later.parentElement = list;
    const { window, document } = makeContext(state);
    assert(window.Tool17Collector.scrollList() && list.scrollTop === 80, "the nested list should move by less than one viewport");
    assert(state.scrollingElement.scrollTop === 0, "the outer document should not scroll when the list has its own scrollbar");
    assert(window.Tool17Collector.scrollList() && list.scrollTop === 120, "the next move should reach the list bottom");
    assert(window.Tool17Collector.readPage().listLoading, "a visible loading indicator tells the reader to keep waiting");
    state.documentQueries[loadingSelector] = [];
    state.cards.push(later);
    const result = window.Tool17Collector.readPage();
    assert(!result.listLoading && result.jobs.map(job => job.jobId).join(",") === "initial,scrolled", "new cards should become readable without navigation");
    assert(!window.Tool17Collector.scrollList(), "the list cannot move farther once its bottom is reached");

    list.overflowY = "visible";
    assert(window.Tool17Collector.scrollList() && state.scrollingElement.scrollTop === 112, "page scrolling should be used if no list ancestor scrolls");
    document.visibilityState = "hidden";
    assert(window.Tool17Collector.scrollList() === "hidden" && state.scrollingElement.scrollTop === 112, "a hidden document cannot reliably trigger scroll loading");
    document.visibilityState = "visible";
    state.documentQueries[".geetest_panel"] = [node("安全验证")];
    assert(!window.Tool17Collector.scrollList() && window.Tool17Collector.readPage().state === "blocked", "a challenge should stop scrolling");
});

run("external pagination anchor is ignored", function () {
    const next = node("下一页", { attributes: { href: "https://example.com/web/geek/jobs?city=101230200&query=AI&page=2", rel: "next" } });
    const app = makeContext({
        href: "https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI&page=1",
        cards: [makeCard("one", "厦门星河有限公司", "")],
        anchors: [next],
        documentQueries: { "a[rel='next']": [next] }
    });
    const result = app.context.window.Tool17Collector.readPage();
    assert(result.nextPageUrl === "", "external site links must not become pagination targets");
});

run("collector returns more than five visible cards", function () {
    const cards = [];
    for (let i = 0; i < 7; i++) cards.push(makeCard("many-" + i, "厦门星河有限公司", ""));
    const app = makeContext({
        href: "https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI",
        cards
    });
    const result = app.context.window.Tool17Collector.readPage();
    assert(result.jobs.length === 7, "collector must return every visible card without a five-item cap");
});

run("visible pagination button without href clicks and exposes changed page", function () {
    const app = makeContext({
        href: "https://www.zhipin.com/web/geek/jobs?city=101230200&query=AI",
        cards: [makeCard("page-one", "厦门星河有限公司", "")]
    });
    const container = node("", { className: "ui-pagination" });
    const button = node("下一页", {
        className: "ui-page-next",
        parentElement: container,
        onClick() { app.state.cards = [makeCard("page-two", "厦门星河有限公司", "")]; }
    });
    app.state.documentQueries = { ".ui-pagination button": [button] };
    let result = app.context.window.Tool17Collector.readPage();
    assert(result.canClickNextPage === true && result.nextPageUrl === "", "a visible URL-less next button should be exposed for a safe click");
    assert(app.context.window.Tool17Collector.clickNextPage() === true, "expected the visible button to be clicked");
    result = app.context.window.Tool17Collector.readPage();
    assert(result.jobs[0].jobId === "page-two", "the next page must expose a changed job set after clicking");
});

run("explicit offline message is distinguished from an unknown detail page", function () {
    const offline = makeContext({
        href: "https://www.zhipin.com/job_detail/closed-1.html",
        bodyText: "抱歉，該职位已停止招聘",
        documentSingle: { ".job-detail": null },
        documentQueries: { ".job-status": [node("该职位已停止招聘")] }
    });
    const offlineResult = offline.context.window.Tool17Collector.readPage();
    assert(offlineResult.state === "offline" && offlineResult.availability === "offline", "explicit closed status should be returned as offline");

    const unknown = makeContext({
        href: "https://www.zhipin.com/job_detail/unknown-1.html",
        bodyText: "页面暂时无法显示",
        documentSingle: { ".job-detail": null }
    });
    const unknownResult = unknown.context.window.Tool17Collector.readPage();
    assert(unknownResult.state === "unsupported", "unknown detail page must not be interpreted as offline");
});

run("unrelated sidebar offline text does not hide the target job detail", function () {
    const jobDescription = node("", {
        queries: {
            ".job-sec-title": [node("职位描述")],
            ".job-sec-text": [node("负责开发 RAG 知识库应用并集成大模型")]
        }
    });
    const detail = node("目标职位详情", { queries: { ".job-detail-section": [jobDescription] } });
    const app = makeContext({
        href: "https://www.zhipin.com/job_detail/active-target.html",
        bodyText: "目标职位 Agent 应用开发 8-12K。侧栏推荐职位：该职位已停止招聘。",
        documentSingle: {
            ".job-detail": detail,
            ".job-banner .name h1": node("Agent应用开发工程师"),
            ".job-banner .job-location": node("厦门·湖里区"),
            ".job-banner .company-name": node("厦门示例科技有限公司"),
            ".job-banner .salary": node("8-12K")
        },
        documentQueries: { ".job-status": [node("该职位已停止招聘")] }
    });
    const result = app.context.window.Tool17Collector.readPage();
    assert(result.state === "ok" && result.availability === "active", "a sidebar status must not mark the target detail offline");
    assert(result.jobs.length === 1 && result.jobs[0].description.indexOf("负责开发 RAG 知识库应用") >= 0,
        "the valid target job description must be collected despite unrelated sidebar text");
});

run("BOSS not-found page is only skippable for a job detail", function () {
    const title = "您访问的页面不存在-BOSS直聘";
    const detailUrl = "https://www.zhipin.com/job_detail/missing-1.html";
    const missing = makeContext({ href: detailUrl, title });
    const detailResult = missing.window.Tool17Collector.readPage();
    assert(detailResult.state === "not_found" && !detailResult.availability, "missing page does not establish recruitment status");

    const search = makeContext({ href: "https://www.zhipin.com/web/geek/jobs?query=AI", title });
    assert(search.window.Tool17Collector.readPage().state === "unsupported", "a missing search page must still stop the sync");

    const challenge = makeContext({ href: detailUrl, title, bodyText: "请完成安全验证" });
    assert(challenge.window.Tool17Collector.readPage().state === "blocked", "a visible challenge must take precedence");
});

process.stdout.write("PASS " + passed + " collector fixture cases\n");
