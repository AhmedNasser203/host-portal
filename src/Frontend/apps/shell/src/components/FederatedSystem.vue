<script setup lang="ts">
/**
 * Mounts a system's federated module into the shell's own page. The module gets a context (who is signed in, the
 * theme, its base path) and callbacks to move, report its path and show toasts. It is mounted once per system;
 * later path and theme changes reach it through the listeners, so it keeps its state.
 */
import { joinPath, type PortalRemoteContext, type PortalTheme } from "@host-portal/portal-sdk";
import { computed, onBeforeUnmount, onMounted, shallowRef, toRaw, useTemplateRef, watch } from "vue";
import { loadSystemModule } from "../remotes";
import type { SystemViewEmits, SystemViewProps } from "./types";

const props = defineProps<SystemViewProps>();
const emit = defineEmits<SystemViewEmits & { useFallback: [] }>();

const container = useTemplateRef<HTMLDivElement>("container");
const state = shallowRef<"loading" | "ready" | Error>("loading");
const failure = computed(() => (state.value instanceof Error ? state.value : null));

// Plain variables, not refs: the template never shows them, so Vue need not watch them.
const themeListeners = new Set<(theme: PortalTheme) => void>();
const pathListeners = new Set<(path: string) => void>();
let reportedPath = props.path;
let unmount: (() => void) | undefined;
let cancelled = false;

onMounted(() => {
  const element = container.value!;
  const { system } = props;
  const context: PortalRemoteContext = {
    systemId: system.id,
    basePath: system.basePath,
    path: props.path,
    user: toRaw(props.user),
    theme: toRaw(props.theme),
    navigate: (target) => emit("navigate", target),
    reportPath: (path) => {
      if (path === reportedPath) return;
      reportedPath = path;
      emit("pathChange", path, false);
    },
    notify: (toast) => emit("toast", toast),
    onThemeChange: (listener) => { themeListeners.add(listener); return () => themeListeners.delete(listener); },
    onPathChange: (listener) => { pathListeners.add(listener); return () => pathListeners.delete(listener); },
  };

  loadSystemModule(system.frontend)
    .then((module) => module.mount(element, context))
    .then((dispose) => {
      if (cancelled) dispose();
      else { unmount = dispose; state.value = "ready"; }
    })
    .catch((error: Error) => {
      console.error(`Could not load ${system.id}`, error);
      if (!cancelled) state.value = error;
    });
});

onBeforeUnmount(() => {
  cancelled = true;
  unmount?.();
  container.value?.replaceChildren();
});

watch(() => props.theme, (theme) => themeListeners.forEach((l) => l(toRaw(theme))));

// The address bar changed (back button, a link): tell the module, unless it was the module that moved.
watch(() => props.path, (path) => {
  if (path === reportedPath) return;
  reportedPath = path;
  pathListeners.forEach((l) => l(path));
});
</script>

<template>
  <div class="system federated" :data-system-id="system.id">
    <p v-if="state === 'loading'" class="muted loading">Loading {{ system.name }}…</p>
    <div v-if="failure" class="banner error" role="alert">
      <strong>{{ system.name }} could not be loaded.</strong> {{ failure.message }}
      <button class="link-button" @click="emit('useFallback')">Open its page instead</button> ·
      <a :href="joinPath(system.basePath, path)" target="_blank" rel="noopener">Open in a new tab</a>
    </div>
    <!-- The module renders in here. Vue leaves this element's insides to it. -->
    <div ref="container" class="remote-root" />
  </div>
</template>
