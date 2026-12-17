<script setup lang="ts">
/** Administration: the systems in the menu, people's access, and what happened. Only portal admins get here. */
import type { PortalUser } from "@host-portal/portal-sdk";
import { computed } from "vue";
import ActivityAdmin from "./ActivityAdmin.vue";
import PeopleAdmin from "./PeopleAdmin.vue";
import SystemsAdmin from "./SystemsAdmin.vue";
import { adminTab, tabs } from "./tabs";

const props = defineProps<{ user: PortalUser; path: string }>();
const emit = defineEmits<{ systemsChanged: [] }>();

const tab = computed(() => adminTab(props.path));
</script>

<template>
  <section class="admin">
    <h1>Administration</h1>
    <nav class="tabs" aria-label="Administration">
      <a v-for="t in tabs" :key="t.id" :href="`#/admin/${t.id}`" :class="{ active: t.id === tab }"
        :aria-current="t.id === tab ? 'page' : undefined">{{ t.label }}</a>
    </nav>
    <SystemsAdmin v-if="tab === 'systems'" @changed="emit('systemsChanged')" />
    <PeopleAdmin v-else-if="tab === 'people'" :current-user-id="user.id" />
    <ActivityAdmin v-else />
  </section>
</template>
