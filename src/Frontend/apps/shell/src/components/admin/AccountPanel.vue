<script setup lang="ts">
/** One person's account: their ways to sign in, whether they may sign in, and the roles an admin gave them. */
import { computed, onMounted, ref } from "vue";
import { api } from "../../api";
import { ADMIN_ROLE, isValidRole, when, type AccountDetails } from "./types";

const props = defineProps<{ accountId: string; isSelf: boolean }>();
const emit = defineEmits<{ close: []; changed: [] }>();

const account = ref<AccountDetails | null>(null);
const knownRoles = ref<string[]>([]);
const active = ref(true);
const granted = ref<string[]>([]);
const newRole = ref("");
const busy = ref(false);
const error = ref<string | null>(null);
const notice = ref<string | null>(null);
const path = `/api/admin/accounts/${encodeURIComponent(props.accountId)}`;

function show(details: AccountDetails) {
  account.value = details;
  active.value = details.isActive;
  granted.value = details.grantedRoles;
}

onMounted(() => {
  Promise.all([api<AccountDetails>(path), api<string[]>("/api/admin/roles")])
    .then(([details, roles]) => { show(details); knownRoles.value = roles; })
    .catch((e: Error) => { error.value = e.message; });
});

async function run(call: () => Promise<AccountDetails>, done: string) {
  busy.value = true;
  error.value = null;
  notice.value = null;
  try {
    show(await call());
    notice.value = done;
    emit("changed");
  } catch (e) {
    error.value = (e as Error).message;
  } finally {
    busy.value = false;
  }
}

// computed(): worked out again only when what it reads changes.
const fromSignIns = computed(() => new Set(account.value?.logins.flatMap((l) => l.roles) ?? []));
const roleChoices = computed(() => [...new Set([...knownRoles.value, ...granted.value])].sort());
const losesOwnAdmin = computed(() => props.isSelf && !fromSignIns.value.has(ADMIN_ROLE) && !granted.value.includes(ADMIN_ROLE));
const changed = computed(() => !!account.value
  && (active.value !== account.value.isActive || granted.value.join() !== account.value.grantedRoles.join()));

function toggle(role: string) {
  granted.value = granted.value.includes(role) ? granted.value.filter((r) => r !== role) : [...granted.value, role].sort();
}

function addRole() {
  const role = newRole.value.trim();
  if (isValidRole(role) && !granted.value.includes(role)) granted.value = [...granted.value, role].sort();
  newRole.value = "";
}

const save = () => run(() => api<AccountDetails>(`${path}/access`, {
  method: "PUT",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ isActive: active.value, grantedRoles: granted.value }),
}), "Saved. Role changes reach the person's portal the next time they sign in.");

function unlink(provider: string, key: string) {
  if (!confirm(`Remove ${provider} sign-in for ${account.value?.displayName}?`)) return;
  void run(() => api<AccountDetails>(`${path}/logins?${new URLSearchParams({ provider, key })}`, { method: "DELETE" }),
    "The sign-in was removed.");
}
</script>

<template>
  <aside v-if="!account" class="account-panel">
    <p v-if="error" class="banner error">{{ error }}</p>
    <p v-else class="muted">Loading…</p>
  </aside>
  <aside v-else class="account-panel" :aria-label="`Account of ${account.displayName}`" data-testid="account-panel">
    <div class="panel-title">
      <h2>{{ account.displayName }}</h2>
      <button class="link-button" @click="emit('close')">Close</button>
    </div>
    <p class="muted small">
      {{ account.userName }}{{ account.email ? ` · ${account.email}` : "" }} · account id <code>{{ account.id }}</code><br />
      Created {{ when(account.createdAtUtc) }} · last signed in {{ when(account.lastSignInAtUtc) }}
    </p>

    <h3>Ways to sign in</h3>
    <ul class="logins">
      <li v-for="l in account.logins" :key="`${l.provider}/${l.providerKey}`">
        <strong>{{ l.provider }}</strong> <span v-if="l.providerUserName">as {{ l.providerUserName }}</span>
        <div class="muted small">
          Linked {{ when(l.linkedAtUtc) }} · last used {{ when(l.lastUsedAtUtc) }}
          <template v-if="l.roles.length > 0"> · gives <code v-for="r in l.roles" :key="r" class="role">{{ r }}</code></template>
        </div>
        <button class="link-button danger" :disabled="busy || account.logins.length < 2"
          :title="account.logins.length < 2 ? 'The only way to sign in cannot be removed' : undefined"
          @click="unlink(l.provider, l.providerKey)">Remove</button>
      </li>
    </ul>

    <h3>Access</h3>
    <label class="check">
      <input v-model="active" type="checkbox" :disabled="isSelf" />
      May sign in<template v-if="isSelf"> (you cannot switch off your own account)</template>
    </label>
    <p class="muted small">Roles from the ways they sign in come and go with the directory or provider. Roles ticked
      here are given by an admin and stay until taken away.</p>
    <ul class="role-choices">
      <li v-for="role in roleChoices" :key="role">
        <label class="check">
          <input type="checkbox" :checked="granted.includes(role)" @change="toggle(role)" />
          <code>{{ role }}</code><span v-if="fromSignIns.has(role)" class="muted small"> (also from a sign-in)</span>
        </label>
      </li>
    </ul>
    <form class="add-role" @submit.prevent="addRole">
      <input v-model="newRole" placeholder="another-role" aria-label="Role to give" />
      <button type="submit" class="button" :disabled="!isValidRole(newRole.trim())">Add role</button>
    </form>
    <p v-if="losesOwnAdmin" class="banner warning">You cannot take away your own admin role.</p>
    <p v-if="error" class="banner error">{{ error }}</p>
    <p v-if="notice" class="banner">{{ notice }}</p>
    <div class="actions">
      <button class="button primary" :disabled="busy || !changed || losesOwnAdmin" @click="save">Save access</button>
    </div>
  </aside>
</template>
