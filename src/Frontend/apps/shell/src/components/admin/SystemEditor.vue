<script setup lang="ts">
/** One system's settings as a form, shown in place of its row in the systems table. */
import { computed, reactive, ref } from "vue";
import { api } from "../../api";
import { icons } from "../../icons";
import { isValidRole, type AdminSystem, type SystemSettingsUpdate } from "./types";

const props = defineProps<{ system: AdminSystem; roles: string[] }>();
const emit = defineEmits<{ saved: [system: AdminSystem]; cancel: [] }>();

// reactive(): the form's fields, changed in place by v-model.
const form = reactive<SystemSettingsUpdate>({
  name: props.system.name, description: props.system.description, icon: props.system.icon,
  requiredRole: props.system.requiredRole, enabled: props.system.enabled, sortOrder: props.system.sortOrder,
});
const busy = ref(false);
const error = ref<string | null>(null);
const roleProblem = computed(() => !!form.requiredRole && !isValidRole(form.requiredRole));
const url = `/api/admin/systems/${encodeURIComponent(props.system.id)}`;

async function run(call: () => Promise<AdminSystem>) {
  busy.value = true;
  error.value = null;
  try {
    emit("saved", await call());
  } catch (e) {
    error.value = (e as Error).message;
  } finally {
    busy.value = false;
  }
}

const save = () => run(() => api<AdminSystem>(url, {
  method: "PUT",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ ...form, requiredRole: form.requiredRole || null }),
}));
const reset = () => run(() => api<AdminSystem>(`${url}/settings`, { method: "DELETE" }));

const valueOf = (event: Event) => (event.target as HTMLInputElement).value;
</script>

<template>
  <tr class="editing" :data-system-id="system.id">
    <td colspan="5">
      <form class="admin-form" @submit.prevent="save">
        <label>Name<input v-model="form.name" maxlength="80" required /></label>
        <label>Description<input v-model="form.description" maxlength="300" /></label>
        <label>Icon
          <select v-model="form.icon">
            <option v-for="(glyph, name) in icons" :key="name" :value="name">{{ glyph }} {{ name }}</option>
            <option v-if="!(form.icon in icons)" :value="form.icon">{{ form.icon }}</option>
          </select>
        </label>
        <label>Role needed to open it
          <input :list="`roles-${system.id}`" :value="form.requiredRole ?? ''" placeholder="Anyone signed in"
            :aria-invalid="roleProblem ? true : undefined" @input="form.requiredRole = valueOf($event).trim() || null" />
          <datalist :id="`roles-${system.id}`"><option v-for="r in roles" :key="r" :value="r" /></datalist>
        </label>
        <label>Position in the menu
          <input type="number" min="-1000" max="1000" :value="form.sortOrder ?? ''" placeholder="By name"
            @input="form.sortOrder = valueOf($event) === '' ? null : Number(valueOf($event))" />
        </label>
        <label class="check">
          <input v-model="form.enabled" type="checkbox" />
          Switched on (shown in the menu and reachable)
        </label>
        <p class="muted small">
          Configured: {{ system.configured.name }}, role {{ system.configured.requiredRole ?? "none" }}. Reached at
          <code>{{ system.connection.destination || "(not set)" }}</code>.
        </p>
        <p v-if="roleProblem" class="banner warning">Role names use lower-case letters, digits, dots, dashes and underscores.</p>
        <p v-if="error" class="banner error">{{ error }}</p>
        <div class="actions">
          <button type="submit" class="button primary" :disabled="busy || roleProblem">Save</button>
          <button type="button" class="button" :disabled="busy" @click="emit('cancel')">Cancel</button>
          <button v-if="system.customized" type="button" class="button" :disabled="busy" @click="reset">Back to configured</button>
        </div>
      </form>
    </td>
  </tr>
</template>
