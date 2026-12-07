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
    function scrollList() {
        if (location.pathname.toLowerCase() !== "/web/geek/jobs" || hasChallenge()) return false;
        if (document.visibilityState === "hidden") return "hidden";
        var cards = listCards();
        if (!cards.length) return false;
        var root = document.scrollingElement || document.documentElement;
        var target = cards[0].parentElement;
        while (target && target !== root) {
            var overflow = window.getComputedStyle(target).overflowY;
            if (/^(auto|scroll|overlay)$/.test(overflow) && target.clientHeight > 0 && target.scrollHeight > target.clientHeight + 1) break;
            target = target.parentElement;
        }
        target = target || root;
        if (!target || !target.clientHeight) return false;
        var top = target.scrollTop;
        var next = Math.min(top + Math.max(1, Math.floor(target.clientHeight * 0.8)), target.scrollHeight - target.clientHeight);
        if (next <= top) return false;
        target.scrollTo({ top: next, behavior: "instant" });
        return target.scrollTop > top;
    }
    function isListLoading() {
        var selector = ".job-list-loading, .loading-more, .infinite-scroll-loading, " +
            ".job-list-box .loading, .job-list-wrapper .loading, .job-list-container .loading, " +
            ".job-list-box[aria-busy='true'], .job-list-wrapper[aria-busy='true'], .job-list-container[aria-busy='true']";
        var nodes = document.querySelectorAll(selector);
        for (var i = 0; i < nodes.length; i++) {
            if (isVisible(nodes[i]) && !/没有更多|暂无更多|已全部加载|已加载全部|点击加载|上滑加载|下拉加载/.test(clean(nodes[i]))) return true;
        }
        return false;
    }
    function readRecruiterActivity(root, isDetail) {
        var recruiters = ".job-boss-info, .boss-info";
        var activityLabels = isDetail ? ".job-boss-info .boss-active-time, .boss-info .boss-active-time, " +
            ".job-boss-info .boss-online-tag, .boss-info .boss-online-tag" : ".boss-active-time, .boss-online-tag";
        var nodes = root.querySelectorAll(activityLabels);
        for (var i = 0; i < nodes.length; i++) {
            if (isDetail && isInUnrelatedStatusRegion(nodes[i])) continue;
            var label = clean(nodes[i]);
            if (label) return label;
        }
        var blocks = root.querySelectorAll(recruiters);
        for (var j = 0; j < blocks.length; j++) {
            if (isDetail && isInUnrelatedStatusRegion(blocks[j])) continue;
            var spans = blocks[j].querySelectorAll("span");
            for (var k = 0; k < spans.length; k++) {
                var text = clean(spans[k]);
                if (/^(?:在线|(?:刚刚|今天|今日|昨日|昨天|本周|本月|近期|近?\s*\d+\s*(?:小时|日|天|周|个?月|年)\s*(?:前|内))活跃)$/.test(text))
                    return text;
            }
        }
        return "";
    }
    function readCard(card) {
        var link = card.querySelector("a[href*='/job_detail/']");
        var url = absoluteUrl(link);
        var title = firstText(card, [".job-name", ".job-title", "a[href*='/job_detail/']"]);
        var salary = firstText(card, [".job-salary", ".salary"]);
        var company = firstText(card, [".company-name", ".boss-name"]);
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
            url: url, description: description, publishDateText: dateText, availability: "active",
            recruiterActivityText: readRecruiterActivity(card, false)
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
            url: window.location.href, description: description, publishDateText: dateText, availability: "active",
            recruiterActivityText: readRecruiterActivity(document, true)
        };
    }
    function hasExplicitOfflineMessage(text) {
        return /(?:(?:该|此|当前)?(?:职位|岗位)(?:已经|已|不再|暂不)?(?:下线|关闭|停止招聘|不再招聘|结束招聘)|招聘(?:已)?结束|该职位已失效)/.test(text || "");
    }
    function isInUnrelatedStatusRegion(node) {
        var current = node ? node.parentElement : null;
        while (current && current !== document.body) {
            if (/sider|sidebar|recommend|related|similar|aside|job-card|job-list/i.test(String(current.className || ""))) return true;
            current = current.parentElement;
        }
        return false;
    }
    function offlineEvidence(hasReadableDetail) {
        var targetSelectors = [".job-banner .status", ".job-banner .job-status", ".job-primary .status", ".job-primary .job-status"];
        for (var i = 0; i < targetSelectors.length; i++) {
            var targetNodes = document.querySelectorAll(targetSelectors[i]);
            for (var j = 0; j < targetNodes.length; j++) {
                if (isInUnrelatedStatusRegion(targetNodes[j])) continue;
                var targetStatus = clean(targetNodes[j]);
                if (targetStatus && hasExplicitOfflineMessage(targetStatus)) return targetStatus;
            }
        }
        if (hasReadableDetail) return "";

        var shortPageText = clean(document.body);
        if (!shortPageText || shortPageText.length > 600) return "";
        var selectors = [".job-detail-status", ".job-detail-status-box", ".job-status"];
        for (var i = 0; i < selectors.length; i++) {
            var nodes = document.querySelectorAll(selectors[i]);
            for (var j = 0; j < nodes.length; j++) {
                if (isInUnrelatedStatusRegion(nodes[j])) continue;
                var status = clean(nodes[j]);
                if (status && hasExplicitOfflineMessage(status)) return status;
            }
        }
        return "";
    }
    function queryValue(url, name) {
        return url.searchParams.get(name) || "";
    }
    function isBossSearchPageUrl(url, current) {
        return (url.protocol === "http:" || url.protocol === "https:") &&
            /(^|\.)zhipin\.com$/i.test(url.hostname) &&
            url.pathname.toLowerCase() === current.pathname.toLowerCase() &&
            url.pathname.toLowerCase() === "/web/geek/jobs" &&
            (!queryValue(current, "city") || queryValue(current, "city") === queryValue(url, "city")) &&
            (!queryValue(current, "query") || queryValue(current, "query") === queryValue(url, "query"));
    }
    function nextPageUrl() {
        var current;
        try { current = new URL(window.location.href); }
        catch (e) { return ""; }
        if (current.pathname.toLowerCase() !== "/web/geek/jobs") return "";
        var candidates = [];
        var selectors = ["a[rel='next']", ".ui-page-next a", "a.ui-page-next", ".ui-pagination a.next", ".pagination a.next", "a[aria-label*='下一页']", "a[title*='下一页']", "button[aria-label*='下一页']", "button[title*='下一页']", ".ui-page-next button", "button.next-page"];
        for (var i = 0; i < selectors.length; i++) {
            var matches = document.querySelectorAll(selectors[i]);
            for (var j = 0; j < matches.length; j++) candidates.push(matches[j]);
        }
        var anchors = document.querySelectorAll("a");
        for (var k = 0; k < anchors.length; k++) {
            var anchor = anchors[k];
            var label = [clean(anchor), anchor.getAttribute("aria-label") || "", anchor.getAttribute("title") || "", anchor.getAttribute("rel") || ""]
                .join(" ").toLowerCase();
            if (/下一页|下页|next|»|›/.test(label)) candidates.push(anchor);
        }
        var seen = {};
        for (var n = 0; n < candidates.length; n++) {
            var node = candidates[n];
            if (!node || !isVisible(node)) continue;
            var className = String(node.className || "");
            if (/disabled|disable/i.test(className) || node.getAttribute("aria-disabled") === "true" || node.getAttribute("disabled") !== null) continue;
            var parentClass = node.parentElement ? String(node.parentElement.className || "") : "";
            if (/disabled|disable/i.test(parentClass)) continue;
            var href = node.getAttribute("href") || node.getAttribute("data-url") || node.getAttribute("data-href") || node.getAttribute("data-next-url");
            if (!href || href === "#" || href.toLowerCase().indexOf("javascript:") === 0) continue;
            var next;
            try { next = new URL(href, current.href); }
            catch (e) { continue; }
            if (!isBossSearchPageUrl(next, current)) continue;
            next.hash = "";
            if (seen[next.href]) continue;
            seen[next.href] = true;
            return next.href;
        }
        return "";
    }
    function isPaginationControl(node) {
        var current = node;
        while (current && current !== document.body) {
            if (/pagination|pager|page-list|ui-page/i.test(String(current.className || ""))) return true;
            current = current.parentElement;
        }
        return false;
    }
    function findClickableNextButton() {
        var selectors = [".ui-pagination button", ".pagination button", ".ui-page button", ".page-list button", "button.ui-page-next", "button[aria-label*='下一页']", "button[title*='下一页']"];
        for (var i = 0; i < selectors.length; i++) {
            var nodes = document.querySelectorAll(selectors[i]);
            for (var j = 0; j < nodes.length; j++) {
                var node = nodes[j];
                if (!isPaginationControl(node) || !isVisible(node)) continue;
                var label = [clean(node), node.getAttribute("aria-label") || "", node.getAttribute("title") || "", node.className || ""]
                    .join(" ").toLowerCase();
                if (!/下一页|下页|next|»|›/.test(label)) continue;
                if (/disabled|disable/i.test(String(node.className || "")) || node.disabled === true || node.getAttribute("aria-disabled") === "true") continue;
                return node;
            }
        }
        return null;
    }
    function clickNextPage() {
        var button = findClickableNextButton();
        if (!button || typeof button.click !== "function") return false;
        button.click();
        return true;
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
        var pageUrl = window.location.href;
        if (hasChallenge()) return { state: "blocked", pageType: "unknown", pageUrl: pageUrl, message: "页面要求完成安全验证；请在 BOSS 网页标签中手动处理后重新开始", jobs: [] };
        if (/\/job_detail\//i.test(window.location.pathname || "")) {
            var detail = readDetail();
            var offlineText = offlineEvidence(!!detail);
            if (offlineText) return { state: "offline", pageType: "detail", availability: "offline", pageUrl: pageUrl, message: "BOSS 页面明确提示该职位已下线或停止招聘", jobs: [] };
            if (detail) return { state: "ok", pageType: "detail", availability: "active", pageUrl: pageUrl, message: "已读取职位详情页", jobs: [detail] };
            if (/^\s*您访问的页面不存在\s*[-－–—]\s*BOSS直聘\s*$/i.test(document.title || ""))
                return { state: "not_found", pageType: "detail", pageUrl: pageUrl, message: "BOSS 职位详情页不存在", jobs: [] };
        }
        var isSearch = (window.location.pathname || "").toLowerCase() === "/web/geek/jobs";
        var cards = isSearch ? listCards() : [];
        if (cards.length) {
            var jobs = [];
            for (var i = 0; i < cards.length; i++) {
                var job = readCard(cards[i]);
                if (job.url || job.title) jobs.push(job);
            }
            return { state: jobs.length ? "ok" : "unsupported", pageType: "list", pageUrl: pageUrl, nextPageUrl: nextPageUrl(), canClickNextPage: !!findClickableNextButton(), listLoading: isListLoading(), availability: "active", message: jobs.length ? "读取到 " + jobs.length + " 条职位卡片" : "检测到职位列表容器，但没有可识别的职位字段", jobs: jobs };
        }
        if (document.querySelector(".login-content,.login-form,.login-box") || /\/web\/user\/(?:login|register)/i.test(location.pathname)) {
            return { state: "blocked", pageType: "unknown", pageUrl: pageUrl, message: "当前页面需要登录；请在 BOSS 网页标签中手动登录后重新开始", jobs: [] };
        }
        if (evidenceOfEmpty()) return { state: "empty", pageType: "list", pageUrl: pageUrl, message: "BOSS 页面明确显示没有符合条件的职位", jobs: [] };
        if (document.readyState !== "complete") return { state: "loading", pageType: "unknown", pageUrl: pageUrl, message: "BOSS 页面仍在加载", jobs: [] };
        return { state: "unsupported", pageType: "unknown", pageUrl: pageUrl, message: "页面已打开，但没有识别到职位列表或职位详情；本轮停止且保留现有结果", jobs: [] };
    }
    window.Tool17Collector = window.Tool17Collector || {};
    window.Tool17Collector.readPage = readPage;
    window.Tool17Collector.clickNextPage = clickNextPage;
    window.Tool17Collector.scrollList = scrollList;
    return readPage();
}());
