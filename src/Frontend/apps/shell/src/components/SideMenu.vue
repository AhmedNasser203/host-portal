<script setup lang="ts">
import { formatHashRoute, type SystemManifestEntry } from "@host-portal/portal-sdk";
import { iconFor } from "../icons";

withDefaults(defineProps<{
  systems: SystemManifestEntry[];
  activeId: string | null;
  /** Portal admins also get a link to the administration pages. */
  showAdmin?: boolean;
}>(), { showAdmin: false });
</script>

<template>
  <nav class="sidebar" aria-label="Systems">
    <ul>
      <li v-for="s in systems" :key="s.id">
        <a :href="formatHashRoute(s.id)" :class="{ active: s.id === activeId }" :data-system-id="s.id"
          :aria-current="s.id === activeId ? 'page' : undefined">
          <span aria-hidden="true">{{ iconFor(s.icon) }}</span>
          <span>{{ s.name }}</span>
        </a>
      </li>
    </ul>
    <ul v-if="showAdmin" class="sidebar-admin">
      <li>
        <a href="#/admin" :class="{ active: activeId === 'admin' }" data-testid="admin-link"
          :aria-current="activeId === 'admin' ? 'page' : undefined">
          <span aria-hidden="true">{{ iconFor("settings") }}</span>
          <span>Administration</span>
        </a>
      </li>
    </ul>
  </nav>
</template>
