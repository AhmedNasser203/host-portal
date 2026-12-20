<script setup lang="ts">
import type { PortalTheme, PortalUser } from "@host-portal/portal-sdk";
import { ref } from "vue";
import type { PortalNotification } from "../notifications";

defineProps<{
  user: PortalUser;
  theme: PortalTheme;
  notifications: PortalNotification[];
  unread: number;
}>();

const emit = defineEmits<{
  toggleTheme: [];
  openNotifications: [];
  testNotification: [];
}>();

const open = ref(false);

function toggleBell() {
  if (!open.value) emit("openNotifications");
  open.value = !open.value;
}
</script>

<template>
  <header class="topbar">
    <a class="brand" href="#/">Host portal</a>
    <div class="topbar-actions">
      <button class="icon-button" :title="`Switch to ${theme.mode === 'light' ? 'dark' : 'light'} theme`"
        aria-label="Switch theme" @click="emit('toggleTheme')">{{ theme.mode === "light" ? "🌙" : "☀️" }}</button>
      <div class="bell">
        <button class="icon-button" aria-haspopup="true" :aria-expanded="open" title="Notifications" data-testid="bell"
          @click="toggleBell">
          <span aria-hidden="true">🔔</span>
          <span v-if="unread > 0" class="badge" data-testid="bell-count">{{ unread }}</span>
        </button>
        <div v-if="open" class="panel">
          <div class="panel-header">
            <strong>Notifications</strong>
            <button class="link-button" @click="emit('testNotification')">Send a test</button>
          </div>
          <ul class="notification-list">
            <li v-if="notifications.length === 0" class="empty">Nothing yet.</li>
            <li v-for="n in notifications" :key="n.id">
              <strong>{{ n.title }}</strong><br />
              <span>{{ n.message }}</span><br />
              <span class="meta">{{ n.sourceSystem ?? "portal" }} · {{ new Date(n.createdAt).toLocaleTimeString() }}</span>
              <template v-if="n.link?.startsWith('/#/')"> · <a :href="n.link.slice(1)" @click="open = false">Open</a></template>
            </li>
          </ul>
        </div>
      </div>
      <div class="user">
        <span class="user-name" data-testid="user-name">{{ user.name }}</span>
        <a class="link-button" href="/account/sign-ins" title="See and link the ways you sign in">Sign-in methods</a>
        <form method="post" action="/account/logout">
          <button type="submit" class="link-button">Sign out</button>
        </form>
      </div>
    </div>
  </header>
</template>
