<script setup lang="ts">
import { formatHashRoute, type PortalUser, type SystemManifestEntry } from "@host-portal/portal-sdk";
import { authModes, iconFor } from "../icons";

defineProps<{ user: PortalUser; systems: SystemManifestEntry[]; unknownId: string | null }>();
</script>

<template>
  <section class="welcome">
    <h1>Welcome, {{ user.name }}</h1>
    <p v-if="unknownId" class="banner warning">“{{ unknownId }}” is not one of your systems.</p>
    <p>Pick a system on the left. You are already signed in to each one you have access to.</p>
    <div class="cards">
      <a v-for="s in systems" :key="s.id" class="card" :href="formatHashRoute(s.id)">
        <span class="tag">{{ authModes[s.authMode] ?? s.authMode }}{{ s.frontend.type === "Federated" ? " · module" : "" }}</span>
        <h3>{{ iconFor(s.icon) }} {{ s.name }}</h3>
        <p>{{ s.description }}</p>
      </a>
      <p v-if="systems.length === 0">You do not have access to any system yet. Ask an administrator for access.</p>
    </div>
  </section>
</template>
