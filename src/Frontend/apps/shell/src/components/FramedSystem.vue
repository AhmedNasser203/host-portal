<script setup lang="ts">
/**
 * Shows a system in an iframe on the portal's own origin (through the gateway). Pages that load the bridge client
 * (/portal-bridge/v1.js) get the user, the theme and their base path, and keep the shell's address bar and the
 * frame's height in step. Pages without it still work; they just do not talk to the shell.
 */
import { createFrameBridge, joinPath, type FrameBridge } from "@host-portal/portal-sdk";
import { onBeforeUnmount, onMounted, ref, toRaw, useTemplateRef, watch } from "vue";
import type { SystemViewEmits, SystemViewProps } from "./types";

const props = defineProps<SystemViewProps>();
const emit = defineEmits<SystemViewEmits>();

const frame = useTemplateRef<HTMLIFrameElement>("frame");
// Read once: later moves happen inside the frame or through the bridge, not by reloading the iframe.
const src = joinPath(props.system.basePath, props.path);
const height = ref<number | null>(null);
let bridge: FrameBridge | null = null;
let reportedPath = props.path;
let connected = false;

onMounted(() => {
  const { system } = props;
  bridge = createFrameBridge({
    frame: frame.value!,
    systemId: system.id,
    basePath: system.basePath,
    // toRaw: postMessage can only copy plain objects, not Vue's reactive proxies.
    getContext: () => ({ path: reportedPath, user: toRaw(props.user), theme: toRaw(props.theme) }),
    onReady: () => { connected = true; },
    onNavigated: (path, title) => {
      reportedPath = path;
      emit("pathChange", path, true);
      if (frame.value && title) frame.value.title = `${system.name} · ${title}`;
    },
    onNavigate: (target) => emit("navigate", target),
    onResize: (h) => { height.value = h; },
    onNotify: (toast) => emit("toast", toast),
  });
});

onBeforeUnmount(() => bridge?.dispose());

watch(() => props.theme, (theme) => bridge?.sendTheme(toRaw(theme)));

// The address bar changed (back button, a link, a typed URL): ask the page to follow.
watch(() => props.path, (path) => {
  if (path === reportedPath) return;
  reportedPath = path;
  if (connected) bridge?.navigate(path);
  else if (frame.value) frame.value.src = joinPath(props.system.basePath, path);
});
</script>

<template>
  <div class="system framed" :data-system-id="system.id">
    <iframe ref="frame" :src="src" :title="system.name"
      :style="height ? { height: `max(100%, ${height}px)` } : undefined" />
  </div>
</template>
