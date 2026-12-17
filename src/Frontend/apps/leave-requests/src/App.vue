<script setup lang="ts">
/** The Leave requests UI. The same component runs inside the shell (mount.ts) and as a page of its own (standalone.ts). */
import type { PortalRemoteContext } from "@host-portal/portal-sdk";
import { onBeforeUnmount, onMounted, ref } from "vue";
import { createApi, type LeaveRequest, type Me, type Page } from "./api";
import ApprovalsList from "./ApprovalsList.vue";
import MyRequests from "./MyRequests.vue";

type Tab = "mine" | "approvals";
const tabPath: Record<Tab, string> = { mine: "/", approvals: "/approvals" };
const tabOf = (path: string): Tab => (path.startsWith("/approvals") ? "approvals" : "mine");

const props = defineProps<{ context: PortalRemoteContext }>();
const { context } = props;
const api = createApi(context.basePath);

const tab = ref<Tab>(tabOf(context.path));
const me = ref<Me | null>(null);
const mine = ref<LeaveRequest[]>([]);
const pending = ref<Page<LeaveRequest> | null>(null);
const summary = ref<Record<string, number>>({});
const error = ref<string | null>(null);

// The shell's back and forward buttons move between the tabs.
let stopListening: (() => void) | undefined;
onMounted(() => {
  stopListening = context.onPathChange((path) => { tab.value = tabOf(path); });
  void refresh();
});
onBeforeUnmount(() => stopListening?.());

function show(next: Tab) {
  tab.value = next;
  context.reportPath(tabPath[next]);
}

async function refresh() {
  try {
    const who = await api<Me>("api/me");
    me.value = who;
    const [page, waiting, counts] = await Promise.all([
      api<Page<LeaveRequest>>("api/requests/mine?pageSize=50"),
      who.isApprover ? api<Page<LeaveRequest>>("api/approvals/pending?pageSize=50") : Promise.resolve(null),
      who.isApprover ? api<Record<string, number>>("api/approvals/summary") : Promise.resolve({}),
    ]);
    mine.value = page.items;
    pending.value = waiting;
    summary.value = counts;
    error.value = null;
  } catch (e) {
    error.value = (e as Error).message;
  }
}

async function act(work: () => Promise<unknown>, done?: { title: string; message: string }) {
  try {
    await work();
    if (done) context.notify({ ...done, severity: "success" });
    await refresh();
  } catch (e) {
    error.value = (e as Error).message;
  }
}

const send = (body: Record<string, string | null>) => act(() => api("api/requests", { method: "POST", body }),
  { title: "Leave request sent", message: "It is waiting for approval." });
const cancel = (id: string) => act(() => api(`api/requests/${id}/cancel`, { method: "POST" }));
const approve = (id: string) => act(() => api(`api/approvals/${id}/approve`, { method: "POST", body: {} }),
  { title: "Approved", message: "The employee has been told." });
const reject = (id: string, note: string) => act(() => api(`api/approvals/${id}/reject`, { method: "POST", body: { note } }),
  { title: "Rejected", message: "The employee has been told." });
</script>

<template>
  <div class="lr">
    <header>
      <div>
        <h1>Leave requests</h1>
        <p class="muted">{{ me ? `Signed in as ${me.userName}${me.isApprover ? " · approver" : ""}` : "Loading…" }}</p>
      </div>
      <div v-if="me" class="balance" data-testid="balance">
        <span class="big">{{ me.balance.remaining }}</span>
        <span class="muted">annual days left<br />
          {{ me.balance.approved }} taken · {{ me.balance.pending }} pending · {{ me.balance.allowance }} in {{ me.balance.year }}</span>
      </div>
    </header>

    <p v-if="error" class="banner error" role="alert">{{ error }}</p>

    <nav class="tabs">
      <button :class="['tab', { active: tab === 'mine' }]" @click="show('mine')">My requests</button>
      <button v-if="me?.isApprover" :class="['tab', { active: tab === 'approvals' }]" @click="show('approvals')">
        To approve <span v-if="pending && pending.totalCount > 0" class="count">{{ pending.totalCount }}</span>
      </button>
    </nav>

    <MyRequests v-if="tab === 'mine' || !me?.isApprover" :mine="mine" :send="send" :cancel="cancel" />
    <ApprovalsList v-else :me="me" :pending="pending?.items ?? []" :summary="summary" :approve="approve" :reject="reject" />
  </div>
</template>
