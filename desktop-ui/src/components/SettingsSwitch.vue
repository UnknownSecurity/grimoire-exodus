<script setup lang="ts">
import SquishSwitch from "./vue-bits/SquishSwitch.vue";
defineProps<{ modelValue: boolean; label: string; disabled?: boolean }>();
const emit = defineEmits<{ "update:modelValue": [value: boolean]; change: [value: boolean] }>();
function change(value: boolean) { emit("update:modelValue", value); emit("change", value); }
</script>

<template>
  <SquishSwitch class="settings-toggle" :checked="modelValue" :aria-label="label" :disabled="disabled" @change="change" />
</template>
