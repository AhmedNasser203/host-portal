<script setup lang="ts">
/** Everyone with a portal account: who they are, how they sign in, what they may open, and whether they may sign in. */
import { ref, watch } from "vue";
import { api } from "../../api";
import AccountPanel from "./AccountPanel.vue";
import type { AccountSummary, Page } from "./types";

defineProps<{ currentUserId: string }>();

const search = ref("");
const query = ref("");
const page = ref(1);
const result = ref<Page<AccountSummary> | null>(null);
const selected = ref<string | null>(null);
const error = ref<string | null>(null);

async function load() {
  const params = new URLSearchParams({ page: String(page.value), pageSize: "20" });
  if (query.value) params.set("q", query.value);
  result.value = await api<Page<AccountSummary>>(`/api/admin/accounts?${params}`);
}
const reload = () => load().catch((e: Error) => { error.value = e.message; });

// Loads now, and again whenever the page or the search changes.
watch([page, query], reload, { immediate: true });

function submitSearch() {
  page.value = 1;
  query.value = search.value.trim();
}
</script>

<template>
  <div class="people">
    <form class="search" role="search" @submit.prevent="submitSearch">
      <input v-model="search" type="search" placeholder="Name, user name or email" aria-label="Search people" />
      <button type="submit" class="button">Search</button>
    </form>
    <p v-if="error" class="banner error">{{ error }}</p>
    <p v-if="!result && !error" class="muted">Loading people…</p>
    <template v-if="result">
      <table class="admin-table" data-testid="people-table">
        <thead><tr><th>Person</th><th>Signs in with</th><th>Roles</th><th>Status</th></tr></thead>
        <tbody>
          <tr v-for="a in result.items" :key="a.id" :data-account-id="a.id" :class="{ selected: a.id === selected }">
            <td>
              <button class="link-button" @click="selected = a.id">{{ a.displayName }}</button>
              <div class="muted small">{{ a.userName }}{{ a.email ? ` · ${a.email}` : "" }}</div>
            </td>
            <td class="small">{{ a.providers.join(", ") }}</td>
            <td class="small"><code v-for="r in a.roles" :key="r" class="role">{{ r }}</code></td>
            <td><span v-if="a.isActive" class="pill on">Active</span><span v-else class="pill off">Switched off</span></td>
          </tr>
          <tr v-if="result.items.length === 0"><td colspan="4" class="muted">Nobody matches.</td></tr>
        </tbody>
      </table>
      <div class="pager">
        <button class="button" :disabled="!result.hasPrevious" @click="page--">Previous</button>
        <span class="muted">Page {{ result.page }} of {{ Math.max(1, result.totalPages) }} · {{ result.totalCount }} people</span>
        <button class="button" :disabled="!result.hasNext" @click="page++">Next</button>
      </div>
    </template>
    <!-- :key gives each person a fresh panel. -->
    <AccountPanel v-if="selected" :key="selected" :account-id="selected" :is-self="selected === currentUserId"
      @close="selected = null" @changed="reload" />
  </div>
</template>
