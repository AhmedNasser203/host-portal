<script setup lang="ts">
/** Shows one system: mounted as a federated module when it ships one, otherwise in an iframe with the bridge. */
import { ref } from "vue";
import FederatedSystem from "./FederatedSystem.vue";
import FramedSystem from "./FramedSystem.vue";
import type { SystemViewEmits, SystemViewProps } from "./types";

const props = defineProps<SystemViewProps>();
const emit = defineEmits<SystemViewEmits>();

/** Set when the federated module failed and the user chose its page in an iframe instead. */
const fallback = ref(false);
</script>

<template>
  <FederatedSystem v-if="props.system.frontend.type === 'Federated' && !fallback" v-bind="props"
    @path-change="(path, replace) => emit('pathChange', path, replace)"
    @navigate="(target) => emit('navigate', target)"
    @toast="(toast) => emit('toast', toast)"
    @use-fallback="fallback = true" />
  <FramedSystem v-else v-bind="props"
    @path-change="(path, replace) => emit('pathChange', path, replace)"
    @navigate="(target) => emit('navigate', target)"
    @toast="(toast) => emit('toast', toast)" />
</template>
