<script setup lang="ts">
/** The person's own requests: a form to ask for leave and the history. */
import { ref } from "vue";
import { ApiError, type LeaveRequest } from "./api";
import { dates } from "./format";

// send and cancel are functions, not events, because the form waits for send to finish.
const props = defineProps<{
  mine: LeaveRequest[];
  send(body: Record<string, string | null>): Promise<void>;
  cancel(id: string): Promise<void>;
}>();

const fieldErrors = ref<Record<string, string[]>>({});
const busy = ref(false);

async function submit(event: Event) {
  const form = event.currentTarget as HTMLFormElement;
  const data = Object.fromEntries(new FormData(form)) as Record<string, string>;
  busy.value = true;
  fieldErrors.value = {};
  try {
    await props.send({ ...data, from: data.from || null, to: data.to || null });
    form.reset();
  } catch (e) {
    if (e instanceof ApiError && e.problem?.errors) fieldErrors.value = e.problem.errors;
    else throw e;
  } finally {
    busy.value = false;
  }
}

const err = (name: string) => fieldErrors.value[name]?.join(" ") ?? "";
</script>

<template>
  <section>
    <form class="card" novalidate data-testid="new-request" @submit.prevent="submit">
      <h2>Ask for leave</h2>
      <div class="grid">
        <label>Type
          <select name="type" :aria-invalid="!!err('type') || undefined">
            <option value="Annual">Annual</option><option value="Sick">Sick</option><option value="Unpaid">Unpaid</option>
          </select><small class="field-error">{{ err("type") }}</small>
        </label>
        <label>From <input type="date" name="from" :aria-invalid="!!err('from') || undefined" /><small class="field-error">{{ err("from") }}</small></label>
        <label>To <input type="date" name="to" :aria-invalid="!!err('to') || undefined" /><small class="field-error">{{ err("to") }}</small></label>
      </div>
      <label>Reason <input name="reason" maxlength="500" placeholder="Family trip, doctor's appointment…" :aria-invalid="!!err('reason') || undefined" />
        <small class="field-error">{{ err("reason") }}</small></label>
      <button type="submit" class="primary" :disabled="busy">Send request</button>
    </form>

    <div class="card">
      <h2>History</h2>
      <table>
        <thead><tr><th>Type</th><th>Dates</th><th>Days</th><th>Reason</th><th>Status</th><th></th></tr></thead>
        <tbody data-testid="mine-rows">
          <tr v-for="r in mine" :key="r.id">
            <td>{{ r.type }}</td><td>{{ dates(r) }}</td><td>{{ r.days }}</td><td>{{ r.reason }}</td>
            <td><span :class="['pill', r.status]">{{ r.status }}</span>
              <div v-if="r.decisionNote" class="note">{{ r.decidedBy }}: {{ r.decisionNote }}</div></td>
            <td class="actions"><button v-if="r.status === 'Pending'" class="danger" @click="cancel(r.id)">Cancel</button></td>
          </tr>
        </tbody>
      </table>
      <p v-if="mine.length === 0" class="muted empty">No requests yet.</p>
    </div>
  </section>
</template>
