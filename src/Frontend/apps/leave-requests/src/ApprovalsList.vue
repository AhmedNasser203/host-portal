<script setup lang="ts">
/** An approver's view: counts by status and the requests waiting for a decision. */
import { ref, type Directive } from "vue";
import type { LeaveRequest, Me } from "./api";
import { dates } from "./format";

const props = defineProps<{
  me: Me;
  pending: LeaveRequest[];
  summary: Record<string, number>;
  approve(id: string): Promise<void>;
  reject(id: string, note: string): Promise<void>;
}>();

const rejecting = ref<string | null>(null);
const note = ref("");

/** v-focus: a custom directive that focuses the element when it appears (autofocus only works on page load). */
const vFocus: Directive<HTMLElement> = { mounted: (el) => el.focus() };

async function confirmReject(id: string) {
  await props.reject(id, note.value);
  rejecting.value = null;
  note.value = "";
}
</script>

<template>
  <section>
    <div class="stats">
      <div v-for="(count, status) in summary" :key="status" class="stat"><b>{{ count }}</b><span class="muted">{{ status }}</span></div>
    </div>
    <div class="card">
      <h2>Waiting for a decision</h2>
      <table>
        <thead><tr><th>Employee</th><th>Type</th><th>Dates</th><th>Days</th><th>Reason</th><th></th></tr></thead>
        <tbody data-testid="pending-rows">
          <tr v-for="r in pending" :key="r.id">
            <td>{{ r.employeeName }}</td><td>{{ r.type }}</td><td>{{ dates(r) }}</td><td>{{ r.days }}</td><td>{{ r.reason }}</td>
            <td class="actions">
              <span v-if="r.employeeName === me.userName" class="muted">Your own</span>
              <form v-else-if="rejecting === r.id" @submit.prevent="confirmReject(r.id)">
                <input v-model="note" v-focus required placeholder="Why?" />
                <button type="submit" class="danger">Reject</button>
                <button type="button" @click="rejecting = null">Back</button>
              </form>
              <template v-else>
                <button class="primary" @click="approve(r.id)">Approve</button>
                <button class="danger" @click="rejecting = r.id">Reject</button>
              </template>
            </td>
          </tr>
        </tbody>
      </table>
      <p v-if="pending.length === 0" class="muted empty">Nothing waiting.</p>
    </div>
  </section>
</template>
