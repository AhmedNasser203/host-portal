<script setup lang="ts">
import type { Toast } from "./types";

defineProps<{ toasts: Toast[] }>();
</script>

<template>
  <div class="toasts" aria-live="polite">
    <div v-for="t in toasts" :key="t.id" :class="['toast', t.severity]" role="status">
      <strong>{{ t.title }}</strong><br />
      <span>{{ t.message }}</span>
      <div v-if="t.source" class="meta">{{ t.source }}</div>
    </div>
  </div>
</template>
