<script setup lang="ts">
/**
 * The fixed frame: the top bar (brand, theme, notifications, user), the menu of systems the user may open, and the
 * content area where a system is mounted as a federated module or shown in an iframe.
 */
import type { NavigationTarget, PortalManifest, ToastRequest } from "@host-portal/portal-sdk";
import { computed, onMounted, ref, shallowRef } from "vue";
import { api, isSignedIn, signIn } from "./api";
import AdminPage from "./components/admin/AdminPage.vue";
import { isAdmin } from "./components/admin/types";
import SideMenu from "./components/SideMenu.vue";
import SystemView from "./components/SystemView.vue";
import ToastList from "./components/ToastList.vue";
import TopBar from "./components/TopBar.vue";
import type { Toast } from "./components/types";
import WelcomePage from "./components/WelcomePage.vue";
import { useLiveNotifications, type PortalNotification } from "./notifications";
import { useHashRoute } from "./router";
import { useTheme } from "./theme";

/** The shell's own page at #/admin. No system may use this id (the host refuses it at start-up). */
const ADMIN_ROUTE = "admin";

// shallowRef keeps the manifest a plain object, so its user can be posted to iframes as it is.
const manifest = shallowRef<PortalManifest | null>(null);
const error = ref<string | null>(null);
const { theme, toggle: toggleTheme } = useTheme();
const { route, go } = useHashRoute();
const notifications = ref<PortalNotification[]>([]);
const unread = ref(0);
const toasts = ref<Toast[]>([]);

onMounted(async () => {
  try {
    if (!(await isSignedIn())) return signIn();
    manifest.value = await api<PortalManifest>("/api/manifest");
  } catch (e) {
    error.value = (e as Error).message;
  }
});

// After an admin changes a system, the menu is read again.
function reloadManifest() {
  api<PortalManifest>("/api/manifest").then((m) => { manifest.value = m; }).catch((e: Error) => { error.value = e.message; });
}

function toast(request: ToastRequest, source?: string) {
  const id = crypto.randomUUID();
  toasts.value.push({ id, severity: "info", ...request, source });
  setTimeout(() => { toasts.value = toasts.value.filter((t) => t.id !== id); }, 6000);
}

useLiveNotifications((n) => {
  notifications.value = [n, ...notifications.value].slice(0, 50);
  unread.value++;
  toast({ title: n.title, message: n.message, severity: n.severity }, n.sourceSystem ?? undefined);
}, computed(() => manifest.value !== null), onAccessChanged);

// An admin changed this person's access: the session reads its roles again, then the menu follows. A switched-off
// account gets 401 here, which sends the browser to sign in.
function onAccessChanged() {
  api("/api/session/refresh", { method: "POST" })
    .then(() => api<PortalManifest>("/api/manifest"))
    .then((next) => {
      manifest.value = next;
      toast({ title: "Your access changed", message: "Your menu now shows what you can open.", severity: "info" });
    })
    .catch((e: Error) => console.warn("Could not apply the access change", e));
}

const system = computed(() => manifest.value?.systems.find((s) => s.id === route.value.systemId) ?? null);
const admin = computed(() => (manifest.value ? isAdmin(manifest.value.user.roles) : false));
const showAdmin = computed(() => admin.value && route.value.systemId === ADMIN_ROUTE);
const activeId = computed(() => (showAdmin.value ? ADMIN_ROUTE : system.value?.id ?? null));

function navigate(from: string, target: NavigationTarget) {
  const systemId = target.systemId ?? from;
  if (!manifest.value?.systems.some((s) => s.id === systemId)) {
    toast({ title: "Not available", message: "That system is not in your menu.", severity: "warning" });
    return;
  }
  go(systemId, target.path);
}

function sendTestNotification() {
  api("/api/notifications/test", { method: "POST" })
    .catch((e: Error) => toast({ title: "Could not send", message: e.message, severity: "error" }));
}
</script>

<template>
  <div v-if="error" class="fatal">The portal could not start: {{ error }}</div>
  <div v-else-if="!manifest" class="fatal muted">Loading the portal…</div>
  <template v-else>
    <TopBar :user="manifest.user" :theme="theme" :notifications="notifications" :unread="unread"
      @toggle-theme="toggleTheme" @open-notifications="unread = 0" @test-notification="sendTestNotification" />
    <div class="layout">
      <SideMenu :systems="manifest.systems" :active-id="activeId" :show-admin="admin" />
      <main class="content">
        <AdminPage v-if="showAdmin" :user="manifest.user" :path="route.path" @systems-changed="reloadManifest" />
        <!-- :key makes Vue build a new SystemView when the user moves to another system. -->
        <SystemView v-else-if="system" :key="system.id" :system="system" :path="route.path" :user="manifest.user"
          :theme="theme"
          @path-change="(path, replace) => go(system!.id, path, replace)"
          @navigate="(target) => navigate(system!.id, target)"
          @toast="(t) => toast(t, system!.name)" />
        <WelcomePage v-else :user="manifest.user" :systems="manifest.systems" :unknown-id="route.systemId" />
      </main>
    </div>
    <ToastList :toasts="toasts" />
  </template>
</template>
