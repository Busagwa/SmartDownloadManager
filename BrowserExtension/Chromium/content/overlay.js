// NovaDM in-page download overlay.
//
// Shows a "Download with NovaDM" button over any <video> the user points at, and hands the page URL
// to the desktop app, which shows its own floating prompt with the real title and a one-click
// download. The page URL is what we send, never the element's src: on YouTube, X, Instagram and
// TikTok the <video> is a MediaSource blob, and even a real CDN URL is signed and short-lived. The
// desktop app resolves the page with yt-dlp, which is the only reliable way to get those streams.
//
// Deliberately dependency-free and defensive: a broken overlay must never break the page.

(() => {
    "use strict";

    const HOST_ID = "novadm-overlay-host";
    const HIDE_DELAY_MS = 320;
    const FEEDBACK_MS = 1900;

    let layer = null;
    let button = null;
    let hideTimer = 0;
    let visibleFor = null;

    // Observable state on <html data-novadm-overlay="loaded|hover|error:..."> so the overlay can be
    // diagnosed from devtools without guessing.
    function mark(state) {
        // Turns a host error code into something the person clicking can act on. "desktop_timeout" told the user
// nothing; the real situations are "the app is closed" and "it did not answer".
function novadmDescribeError(response) {
    const code = (response && (response.errorCode || response.error)) || "";
    if (code === "app_not_running") return "NovaDM is not running - open it once, then click again";
    if (code === "desktop_timeout" || code === "desktop_unavailable") return "NovaDM did not answer - is it still starting?";
    if (code === "request_failed") return "NovaDM could not complete that request";
    // The browser could not find the native host at all: NovaDM is not installed, or it has never been
    // opened (the host registration is written on first run). No amount of retrying fixes that, so say what
    // to do instead of repeating the browser's internal error.
    if (/native messaging host not found/i.test(code)) {
        return "NovaDM is not installed, or has not been opened yet - install it and start it once";
    }
    if (/forbidden/i.test(code)) {
        return "This browser is blocking NovaDM - restart it after installing NovaDM";
    }
    return code ? "NovaDM: " + code : "NovaDM did not answer";
}
try { document.documentElement.setAttribute("data-novadm-overlay", state); } catch (error) { /* ignore */ }
    }

    function api() {
        if (typeof browser !== "undefined" && browser.runtime) return browser;
        return chrome;
    }

    function ensureButton() {
        // Single-page apps replace document.body (YouTube does this on navigation and on its theme
        // refresh). That detaches our layer, so a cached reference must be re-checked and rebuilt,
        // otherwise the button silently never appears again for the rest of the session.
        if (button && layer && layer.isConnected) return button;

        layer = null;
        button = null;

        layer = document.createElement("div");
        layer.id = HOST_ID;
        layer.style.cssText = "all:initial;position:fixed;z-index:2147483647;pointer-events:none;left:0;top:0;";

        // Shadow root so the page's CSS cannot restyle the button and our CSS cannot leak into the page.
        const shadow = layer.attachShadow({ mode: "open" });

        button = document.createElement("button");
        button.type = "button";
        button.textContent = "\u2B07 Download with NovaDM";
        button.style.cssText = [
            "pointer-events:auto",
            "display:block",
            "padding:7px 14px",
            "border:0",
            "border-radius:8px",
            "background:linear-gradient(135deg,#3B82F6 0%,#1D4ED8 100%)",
            "color:#fff",
            "font:600 13px/1.2 'Segoe UI',system-ui,sans-serif",
            "letter-spacing:.01em",
            "box-shadow:0 6px 18px rgba(0,0,0,.35)",
            "cursor:pointer",
            "white-space:nowrap",
            "transition:transform .12s ease,filter .12s ease",
            "filter:brightness(1)"
        ].join(";");

        button.addEventListener("mouseenter", () => { button.style.filter = "brightness(1.12)"; });
        button.addEventListener("mouseleave", () => { button.style.filter = "brightness(1)"; });
        button.addEventListener("click", onClick);
        button.addEventListener("pointerover", cancelHide);
        button.addEventListener("pointerout", scheduleHide);

        shadow.appendChild(button);
        (document.body || document.documentElement).appendChild(layer);
        return button;
    }

    function showFor(video) {
        if (!video || !document.contains(video)) return;
        ensureButton();
        visibleFor = video;
        position(video);
        layer.style.display = "block";
    }

    function position(video) {
        const rect = video.getBoundingClientRect();
        if (rect.width < 160 || rect.height < 90) {
            layer.style.display = "none";
            return;
        }
        const width = button ? button.offsetWidth || 180 : 180;
        const left = Math.max(6, Math.min(window.innerWidth - width - 10, rect.right - width - 10));
        const top = Math.max(6, rect.top + 10);
        layer.style.left = left + "px";
        layer.style.top = top + "px";
    }

    function cancelHide() {
        if (hideTimer) { clearTimeout(hideTimer); hideTimer = 0; }
    }

    function scheduleHide() {
        cancelHide();
        hideTimer = setTimeout(() => {
            hideTimer = 0;
            if (layer) layer.style.display = "none";
            visibleFor = null;
        }, HIDE_DELAY_MS);
    }

    function onClick(event) {
        event.preventDefault();
        event.stopPropagation();

        if (!button) return;

        const label = "\u2B07 Download with NovaDM";
        button.disabled = true;
        button.textContent = "Contacting NovaDM\u2026";

        const done = (text) => {
            button.textContent = text;
            setTimeout(() => {
                button.textContent = label;
                button.disabled = false;
            }, FEEDBACK_MS);
        };

        let pending;
        try {
            // The background decides what to send: a media URL the page actually requested when it
            // sniffed one (movie/streaming sites), otherwise this page's URL (YouTube and friends,
            // which yt-dlp resolves itself).
            pending = api().runtime.sendMessage({ type: "novadm-capture", pageUrl: location.href });
        } catch (error) {
            done("NovaDM is not running");
            return;
        }

        if (!pending || typeof pending.then !== "function") {
            done("Sent to NovaDM");
            return;
        }

        pending
            .then((response) => {
                if (response && response.success) {
                    done(response.kind === "stream" ? "Sent the video stream" : "Sent to NovaDM");
                } else {
                    done(novadmDescribeError(response));
                }
            })
            .catch(() => done("NovaDM is not running"));
    }

    // The element under the pointer is usually NOT the <video>: YouTube, X and Instagram all place a
    // poster, a play button or a gradient over it. So fall back to geometry: which video rectangle
    // contains the pointer?
    function videoAt(x, y) {
        const videos = document.querySelectorAll("video");
        for (let i = videos.length - 1; i >= 0; i--) {
            const video = videos[i];
            const rect = video.getBoundingClientRect();
            if (rect.width < 160 || rect.height < 90) continue;
            if (x >= rect.left && x <= rect.right && y >= rect.top && y <= rect.bottom) return video;
        }
        return null;
    }

    // One delegated listener pair keeps this working across single-page navigation, which is how
    // YouTube and X add and remove videos without a page load.
    document.addEventListener("pointerover", (event) => {
        try {
            const target = event.target;
            if (!(target instanceof Element)) return;

            if (layer && (target === layer || layer.contains(target))) { cancelHide(); return; }

            const video = target.closest("video") || videoAt(event.clientX, event.clientY);
            if (!video) return;

            cancelHide();
            showFor(video);
            mark("hover");
        } catch (error) {
            // Never break the page; record why the overlay failed so it is diagnosable from devtools.
            mark("error:" + (error && error.message ? error.message : error));
        }
    }, true);

    document.addEventListener("pointerout", (event) => {
        if (!visibleFor) return;
        const to = event.relatedTarget;
        if (layer && to instanceof Node && (to === layer || layer.contains(to))) { cancelHide(); return; }
        scheduleHide();
    }, true);

    const reposition = () => {
        if (!layer || layer.style.display === "none" || !visibleFor) return;
        if (!document.contains(visibleFor)) { scheduleHide(); return; }
        position(visibleFor);
    };

    window.addEventListener("scroll", reposition, true);
    window.addEventListener("resize", reposition, true);

    mark("loaded");
})();

// ---------------------------------------------------------------- page report
// Tells the background what this page actually contains: the <video> elements a person can see, and whether
// a cross-origin player iframe is embedded. The element information outranks anything sniffed from the
// network (ads are requests too), and the page shape is what lets the popup say "this page cannot be
// captured" instead of silently finding nothing.
(() => {
    let lastSignature = "";

    function reportPage() {
        if (!document.body) return;

        const elements = [];
        for (const video of document.querySelectorAll("video")) {
            const rect = video.getBoundingClientRect();
            elements.push({
                src: video.currentSrc || video.src || "",
                width: video.videoWidth || Math.round(rect.width),
                height: video.videoHeight || Math.round(rect.height),
                duration: Number.isFinite(video.duration) ? video.duration : null
            });
        }

        const hasIframe = !!document.querySelector('iframe[src*="embed"], iframe[src*="player"], iframe[src]');
        const signature = elements.map((e) => `${e.src}|${e.width}x${e.height}`).join(";") + `|${hasIframe}`;
        if (signature === lastSignature) return;
        lastSignature = signature;

        try {
            api().runtime.sendMessage({ type: "novadm-video-elements", elements, hasIframe });
        } catch {
            // The extension was reloaded or the page is going away; nothing to do.
        }
    }

    reportPage();
    setInterval(reportPage, 3000);
    document.addEventListener("DOMContentLoaded", reportPage);
})();