<script setup lang="ts">
/** Every configured system: what the menu shows, who may open it, and whether it is switched on. */
import { onMounted, ref } from "vue";
import { api } from "../../api";
import { authModes, iconFor } from "../../icons";
import SystemEditor from "./SystemEditor.vue";
import { when, type AdminSystem } from "./types";

const emit = defineEmits<{ changed: [] }>();

const systems = ref<AdminSystem[] | null>(null);
const roles = ref<string[]>([]);
const editing = ref<string | null>(null);
const error = ref<string | null>(null);

async function load() {
  const [list, known] = await Promise.all([api<AdminSystem[]>("/api/admin/systems"), api<string[]>("/api/admin/roles")]);
  systems.value = list;
  roles.value = known;
}

onMounted(() => load().catch((e: Error) => { error.value = e.message; }));

function saved(system: AdminSystem) {
  systems.value = systems.value?.map((s) => (s.id === system.id ? system : s)) ?? null;
  editing.value = null;
  emit("changed");
  // The order in the menu may have changed.
  load().catch((e: Error) => { error.value = e.message; });
}
</script>

<template>
  <template v-if="!systems">
    <p v-if="error" class="banner error">{{ error }}</p>
    <p v-else class="muted">Loading systems…</p>
  </template>
  <div v-else>
    <p class="muted">Change how each system appears in the menu and who may open it. Where a system lives and how
      the portal signs people in to it are set in configuration.</p>
    <p v-if="error" class="banner error">{{ error }}</p>
    <table class="admin-table" data-testid="systems-table">
      <thead>
        <tr><th>System</th><th>Who may open it</th><th>Status</th><th>Sign-in</th><th /></tr>
      </thead>
      <tbody>
        <template v-for="s in systems" :key="s.id">
          <SystemEditor v-if="editing === s.id" :system="s" :roles="roles" @saved="saved" @cancel="editing = null" />
          <tr v-else :data-system-id="s.id">
            <td>
              <strong>{{ iconFor(s.icon) }} {{ s.name }}</strong> <span class="muted">({{ s.id }})</span>
              <div class="muted small">{{ s.description }}</div>
              <div v-if="s.customized" class="muted small">Changed {{ when(s.updatedAtUtc) }} by {{ s.updatedByName ?? "an admin" }}</div>
            </td>
            <td><code v-if="s.requiredRole">{{ s.requiredRole }}</code><span v-else>Anyone signed in</span></td>
            <td><span v-if="s.enabled" class="pill on">On</span><span v-else class="pill off">Off</span></td>
            <td class="small">
              {{ authModes[s.connection.authMode] ?? s.connection.authMode }}{{ s.connection.authMode !== "BearerToken"
                ? (s.connection.secretConfigured ? " · secret set" : " · no secret") : "" }}
            </td>
            <td><button class="button" @click="editing = s.id">Edit</button></td>
          </tr>
        </template>
      </tbody>
    </table>
  </div>
</template>
