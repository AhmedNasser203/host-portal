<script setup lang="ts">
/** The central audit store: what every system recorded, newest first. */
import { reactive, ref, shallowRef, watch } from "vue";
import { api } from "../../api";
import { details, type AuditRecord, type Page } from "./types";

interface Filters {
  system: string;
  action: string;
  actorId: string;
}

const fields: { key: keyof Filters; label: string; placeholder: string }[] = [
  { key: "system", label: "System", placeholder: "host-portal" },
  { key: "action", label: "Action", placeholder: "system.settings_changed" },
  { key: "actorId", label: "Person (account id)", placeholder: "" },
];

/** What is typed in the boxes. */
const draft = reactive<Filters>({ system: "", action: "", actorId: "" });
/** What the table shows. A new object on every Filter press, so the watcher below runs even when nothing changed. */
const filters = shallowRef<Filters>({ ...draft });
const page = ref(1);
const result = ref<Page<AuditRecord> | null>(null);
const error = ref<string | null>(null);

watch([filters, page], async () => {
  try {
    const params = new URLSearchParams({ page: String(page.value), pageSize: "25" });
    for (const [key, value] of Object.entries(filters.value)) if (value.trim()) params.set(key, value.trim());
    result.value = await api<Page<AuditRecord>>(`/api/audit?${params}`);
  } catch (e) {
    error.value = (e as Error).message;
  }
}, { immediate: true });

function applyFilters() {
  page.value = 1;
  filters.value = { ...draft };
}
</script>

<template>
  <div>
    <form class="filters" @submit.prevent="applyFilters">
      <label v-for="f in fields" :key="f.key">{{ f.label }}<input v-model="draft[f.key]" :placeholder="f.placeholder" /></label>
      <button type="submit" class="button">Filter</button>
    </form>
    <p v-if="error" class="banner error">{{ error }}</p>
    <template v-if="result">
      <table class="admin-table" data-testid="activity-table">
        <thead><tr><th>When</th><th>System</th><th>What</th><th>Who</th><th>Details</th></tr></thead>
        <tbody>
          <tr v-for="r in result.items" :key="r.id" :class="{ failed: r.outcome !== 'success' }">
            <td class="small">{{ new Date(r.occurredAtUtc).toLocaleString() }}</td>
            <td class="small">{{ r.sourceSystem }}</td>
            <td><code>{{ r.action }}</code><span v-if="r.outcome !== 'success'" class="pill off">{{ r.outcome }}</span>
              <div class="muted small">{{ r.resourceType }}{{ r.resourceId ? ` ${r.resourceId}` : "" }}</div></td>
            <td class="small">{{ r.actorName ?? r.actorId ?? "system" }}</td>
            <td class="small">{{ details(r.dataJson) }}</td>
          </tr>
          <tr v-if="result.items.length === 0"><td colspan="5" class="muted">Nothing matches.</td></tr>
        </tbody>
      </table>
      <div class="pager">
        <button class="button" :disabled="!result.hasPrevious" @click="page--">Newer</button>
        <span class="muted">Page {{ result.page }} of {{ Math.max(1, result.totalPages) }}</span>
        <button class="button" :disabled="!result.hasNext" @click="page++">Older</button>
      </div>
    </template>
  </div>
</template>
