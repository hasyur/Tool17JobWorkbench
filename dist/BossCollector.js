(function () {
    function clean(node) {
        if (!node) return "";
        if (node.nodeType === 1 && node !== document.body && !isVisible(node)) return "";
        return String(node.innerText || (node.nodeType === 1 && isVisible(node) ? node.textContent : "") || "").replace(/\s+/g, " ").trim();
    }
    function firstText(root, selectors) {
        for (var i = 0; i < selectors.length; i++) {
            var node = root.querySelector(selectors[i]);
            var value = clean(node);
            if (value) return value;
        }
        return "";
    }
    function absoluteUrl(anchor) {
        if (!anchor) return "";
        try { return new URL(anchor.getAttribute("href"), location.href).href; }
        catch (e) { return anchor.href || ""; }
    }
    function extractId(url) {
        var match = String(url || "").match(/\/job_detail\/([^/?#]+)/i);
        return match ? match[1].replace(/\.html$/i, "") : "";
    }
    function extractCity(locationText) {
        var value = String(locationText || "").split(/[·•|]/)[0].trim();
        return value;
    }
    function readExperience(text) {
        var match = text.match(/(?:^|[^\d.])((?:工作)?经验不限|无需(?:工作)?经验|无经验要求|在校\s*[/／]\s*应届|在校生|应届(?:毕业)?生|\d+\s*[-－–—~～至到]\s*\d+\s*年|\d+\s*年\s*(?:及?以上|以下|以内|\+))/);
        return match ? match[1] : "";
    }
    function isVisible(node) {
        if (!node) return false;
        var style = window.getComputedStyle(node);
        var rect = node.getBoundingClientRect();
        return style.display !== "none" && style.visibility !== "hidden" && rect.width > 1 && rect.height > 1;
    }
    function hasChallenge() {
        var selectors = [".geetest_panel", ".geetest_holder", ".nc-container", "iframe[src*='captcha']", ".captcha-wrap", ".security-verification", "#captcha"];
        for (var i = 0; i < selectors.length; i++) {
            var nodes = document.querySelectorAll(selectors[i]);
            for (var j = 0; j < nodes.length; j++) if (isVisible(nodes[j])) return true;
        }
        var body = clean(document.body);
        return /拖动滑块.{0,20}验证|向右滑动.{0,20}验证|完成.{0,10}安全验证/.test(body) ||
            /\/(?:security|verify|captcha)(?:\.html|\/|$)/i.test(location.pathname);
    }
    function evidenceOfEmpty() {
        var selectors = [".job-list-empty", ".search-empty", ".no-result", ".job-list-box .empty", ".job-list-box .empty-search"];
        for (var i = 0; i < selectors.length; i++) {
            var emptyNode = document.querySelector(selectors[i]);
            if (emptyNode && isVisible(emptyNode)) return true;
        }
        var body = clean(document.body);
        return /没有找到相关职位|没有符合条件的职位|暂无职位|没有搜索到相关职位/.test(body);
    }
    function listCards() {
        var selectors = [".job-card-box", ".job-card-wrapper", ".job-card-container", "li.job-card"];
        var found = [];
        for (var i = 0; i < selectors.length; i++) {
            var nodes = document.querySelectorAll(selectors[i]);
            if (nodes.length) {
                for (var j = 0; j < nodes.length; j++) found.push(nodes[j]);
                break;
            }
        }
        return found;
    }
    function readCard(card) {
        var link = card.querySelector("a[href*='/job_detail/']");
        var url = absoluteUrl(link);
        var title = firstText(card, [".job-name", ".job-title", "a[href*='/job_detail/']"]);
        var salary = firstText(card, [".job-salary", ".salary"]);
        var company = firstText(card, [".boss-name", ".company-name"]);
        var location = firstText(card, [".company-location", ".job-area", ".job-location"]);
        var cardText = clean(card);
        var infoText = firstText(card, [".job-info", ".job-card-info"]);
        var educationMatch = (infoText + " " + cardText).match(/学历不限|初中及以下|中专\/中技|中专|高中|大专|本科|硕士|博士/);
        var tagNodes = card.querySelectorAll(".tag-list,.job-card-footer,.job-labels,.job-tags");
        var tags = [];
        for (var i = 0; i < tagNodes.length; i++) {
            var tagText = clean(tagNodes[i]);
            if (tagText) tags.push(tagText);
        }
        var description = tags.join("；");
        if (!description && infoText && infoText !== title) description = infoText;
        var dateText = firstText(card, [".job-card-footer .time", ".job-time", ".job-update", "time"]);
        return {
            jobId: extractId(url), title: title, company: company, salaryText: salary,
            city: extractCity(location), locationText: location,
            experience: readExperience(infoText) || readExperience(cardText),
            education: educationMatch ? educationMatch[0] : "",
            url: url, description: description, publishDateText: dateText
        };
    }
    function readDetail() {
        var detail = document.querySelector(".job-detail");
        var bannerTitle = firstText(document, [".job-banner .name h1", ".job-banner h1", ".job-banner .name"]);
        if (!detail || !bannerTitle) return null;
        var locationText = firstText(document, [".job-banner .job-location", ".job-banner .location-address", ".job-primary .job-address", ".job-location"]);
        var company = firstText(document, [".job-banner .company-name", ".sider-company .company-name", ".job-company .name", ".boss-info .boss-name"]);
        var salary = firstText(document, [".job-banner .salary", ".job-banner .job-salary", ".job-primary .salary", ".salary"]);
        var meta = firstText(document, [".job-banner .job-info", ".job-primary .job-info"]);
        var educationMatch = meta.match(/学历不限|中专\/中技|中专|高中|大专|本科|硕士|博士/);
        var dateText = firstText(document, [".job-banner .time", ".job-banner .job-time", ".job-update", "time"]);
        var description = extractDescription(detail);
        return {
            jobId: extractId(window.location.href), title: bannerTitle, company: company, salaryText: salary,
            city: extractCity(locationText), locationText: locationText,
            experience: readExperience(meta),
            education: educationMatch ? educationMatch[0] : "",
            url: window.location.href, description: description, publishDateText: dateText
        };
    }
    function extractDescription(detail) {
        var sections = detail.querySelectorAll(".job-detail-section");
        var selected = [];
        var expected = /职位描述|岗位职责|工作职责|工作内容|任职要求|岗位要求|职位要求|任职资格/;
        for (var i = 0; i < sections.length; i++) {
            if (!isVisible(sections[i])) continue;
            var heading = firstText(sections[i], [".job-sec-title", "h2", "h3", ".title"]);
            if (!expected.test(heading)) continue;
            var textNodes = sections[i].querySelectorAll(".job-sec-text");
            if (textNodes.length) {
                for (var j = 0; j < textNodes.length; j++) {
                    var text = clean(textNodes[j]);
                    if (text) selected.push(text);
                }
            } else {
                var sectionText = clean(sections[i]);
                if (sectionText) selected.push(sectionText);
            }
        }
        if (selected.length) return selected.join("\n\n");
        var knownText = detail.querySelectorAll(".job-sec-text");
        for (var k = 0; k < knownText.length; k++) {
            var fallbackText = clean(knownText[k]);
            if (fallbackText) selected.push(fallbackText);
        }
        return selected.join("\n\n");
    }
    function readPage() {
        if (hasChallenge()) return { state: "blocked", pageType: "unknown", message: "页面要求完成安全验证；请在 BOSS 网页标签中手动处理后重新开始", jobs: [] };
        var cards = listCards();
        if (cards.length) {
            var jobs = [];
            for (var i = 0; i < cards.length; i++) {
                var job = readCard(cards[i]);
                if (job.url || job.title) jobs.push(job);
            }
            return { state: jobs.length ? "ok" : "unsupported", pageType: "list", message: jobs.length ? "读取到 " + jobs.length + " 条职位卡片" : "检测到职位列表容器，但没有可识别的职位字段", jobs: jobs };
        }
        var detail = readDetail();
        if (detail) return { state: "ok", pageType: "detail", message: "已读取职位详情页", jobs: [detail] };
        if (document.querySelector(".login-content,.login-form,.login-box") || /\/web\/user\/(?:login|register)/i.test(location.pathname)) {
            return { state: "blocked", pageType: "unknown", message: "当前页面需要登录；请在 BOSS 网页标签中手动登录后重新开始", jobs: [] };
        }
        if (evidenceOfEmpty()) return { state: "empty", pageType: "list", message: "BOSS 页面明确显示没有符合条件的职位", jobs: [] };
        if (document.readyState !== "complete") return { state: "loading", pageType: "unknown", message: "BOSS 页面仍在加载", jobs: [] };
        return { state: "unsupported", pageType: "unknown", message: "页面已打开，但没有识别到职位列表或职位详情；本轮停止且保留现有结果", jobs: [] };
    }
    window.Tool17Collector = window.Tool17Collector || {};
    window.Tool17Collector.readPage = readPage;
    return readPage();
}());
