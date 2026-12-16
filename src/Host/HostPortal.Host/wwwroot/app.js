// The shell: a fixed frame (header, menu, user) around a content area where each system opens.
// It only talks to the portal's own origin; the session is an HTTP-only cookie and no token reaches this code.
(() => {
    "use strict";

    const icons = { chart: "📊", archive: "🗄️", key: "🔑", calendar: "📅", people: "👥", document: "📄", box: "📦", app: "🧩" };
    const authModes = { BearerToken: "OIDC token", TrustedHeaders: "Signed headers", ApiKey: "API key" };
    const state = { manifest: null, notifications: [], unread: 0 };
    const $ = (id) => document.getElementById(id);

    async function api(path, options = {}) {
        const response = await fetch(path, {
            credentials: "same-origin",
            ...options,
            headers: { "X-CSRF": "1", "Accept": "application/json", ...(options.headers || {}) },
        });
        if (response.status === 401) {
            window.location.href = "/account/login?returnUrl=" + encodeURIComponent(location.pathname + location.hash);
            throw new Error("Not signed in");
        }
        if (!response.ok) {
            const problem = await response.json().catch(() => ({}));
            throw new Error(problem.title || `Request failed (${response.status})`);
        }
        return response.status === 204 || response.status === 202 ? null : response.json();
    }

    function text(tag, value, className) {
        const element = document.createElement(tag);
        element.textContent = value;
        if (className) element.className = className;
        return element;
    }

    function renderMenu() {
        const menu = $("system-menu");
        const cards = $("welcome-cards");
        menu.replaceChildren();
        cards.replaceChildren();

        for (const system of state.manifest.systems) {
            const item = document.createElement("li");
            const link = document.createElement("a");
            link.href = `#/${encodeURIComponent(system.id)}`;
            link.dataset.systemId = system.id;
            link.append(text("span", icons[system.icon] || icons.app), text("span", system.name));
            item.append(link);
            menu.append(item);

            const card = document.createElement("a");
            card.className = "card";
            card.href = link.href;
            card.append(text("span", authModes[system.authMode] || system.authMode, "tag"),
                        text("h3", `${icons[system.icon] || icons.app} ${system.name}`),
                        text("p", system.description));
            cards.append(card);
        }

        if (state.manifest.systems.length === 0) {
            cards.append(text("p", "You do not have access to any system yet. Ask an administrator for access."));
        }
    }

    function route() {
        const id = decodeURIComponent(location.hash.replace(/^#\/?/, ""));
        const system = state.manifest?.systems.find((s) => s.id === id);
        const frame = $("system-frame");

        for (const link of document.querySelectorAll("#system-menu a")) {
            link.classList.toggle("active", link.dataset.systemId === id);
        }

        if (!system) {
            frame.hidden = true;
            frame.removeAttribute("src");
            $("welcome").hidden = false;
            return;
        }

        $("welcome").hidden = true;
        frame.hidden = false;
        if (frame.getAttribute("src") !== system.entryUrl) frame.src = system.entryUrl;
        frame.title = system.name;
    }

    function addNotification(notification, showToast) {
        state.notifications.unshift(notification);
        state.notifications = state.notifications.slice(0, 50);
        if (showToast) {
            state.unread++;
            const toast = text("div", "", `toast ${notification.severity}`);
            toast.append(text("strong", notification.title), document.createElement("br"), text("span", notification.message));
            $("toasts").append(toast);
            setTimeout(() => toast.remove(), 6000);
        }
        renderNotifications();
    }

    function renderNotifications() {
        const list = $("notification-list");
        list.replaceChildren();
        if (state.notifications.length === 0) list.append(text("li", "Nothing yet.", "empty"));
        for (const n of state.notifications) {
            const item = document.createElement("li");
            const when = new Date(n.createdAt).toLocaleTimeString();
            item.append(text("strong", n.title), document.createElement("br"), text("span", n.message),
                        document.createElement("br"), text("span", `${n.sourceSystem || "portal"} · ${when}`, "meta"));
            list.append(item);
        }
        const badge = $("bell-count");
        badge.hidden = state.unread === 0;
        badge.textContent = String(state.unread);
    }

    function wireNotifications() {
        const button = $("bell-button");
        const panel = $("bell-panel");
        button.addEventListener("click", () => {
            panel.hidden = !panel.hidden;
            button.setAttribute("aria-expanded", String(!panel.hidden));
            if (!panel.hidden) { state.unread = 0; renderNotifications(); }
        });
        $("test-notification").addEventListener("click", () =>
            api("/api/notifications/test", { method: "POST" }).catch((error) => console.error(error)));

        if (!window.signalR) return; // The page still works without live notifications.
        const connection = new signalR.HubConnectionBuilder()
            .withUrl("/hubs/notifications")
            .withAutomaticReconnect()
            .build();
        connection.on("notification", (notification) => addNotification(notification, true));
        connection.start().catch((error) => console.warn("Live notifications are not available", error));
    }

    async function start() {
        state.manifest = await api("/api/manifest");
        $("user-name").textContent = state.manifest.user.name;
        $("welcome-title").textContent = `Welcome, ${state.manifest.user.name}`;
        renderMenu();
        route();
        window.addEventListener("hashchange", route);
        wireNotifications();
    }

    start().catch((error) => console.error(error));
})();
