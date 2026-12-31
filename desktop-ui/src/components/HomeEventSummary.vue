<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { ArrowRight, CalendarDays, RefreshCw } from "@lucide/vue";
import { contentOperation, dayKey, localDay, occursOn, type CalendarEvent } from "../homeContent";
import StatusMark from "./vue-bits/StatusMark.vue";

const emit = defineEmits<{ calendar: [] }>();
const events = ref<CalendarEvent[]>([]);
const loading = ref(true), error = ref(false), today = ref(dayKey(new Date()));
let disposed = false, refreshTimer = 0;
const cancellation = new AbortController();
const ongoing = computed(() => events.value.filter(event => occursOn(event, today.value)));
const event = computed(() => ongoing.value[0] ?? events.value.filter(item => item.date > today.value)
  .sort((a, b) => a.date.localeCompare(b.date))[0]);
const heading = computed(() => ongoing.value.length ? "Happening now" : event.value ? "Next on the calendar" : "Artix Calendar");
const dateLabel = computed(() => event.value ? localDay(event.value.date).toLocaleDateString(undefined, { month: "short", day: "numeric" }) : "");
async function load() {
  loading.value = true; error.value = false;
  try {
    const result = await contentOperation<{ events?: CalendarEvent[] }>("home.content.calendar", {}, cancellation.signal);
    if (!disposed) events.value = result.events ?? [];
  } catch { if (!disposed) error.value = true; }
  finally { if (!disposed) loading.value = false; }
}
onMounted(() => {
  void load();
  refreshTimer = window.setInterval(() => { today.value = dayKey(new Date()); }, 60000);
});
onBeforeUnmount(() => { disposed = true; cancellation.abort(); window.clearInterval(refreshTimer); });
</script>

<template>
  <section class="home-event-summary home-accordion" aria-label="Calendar quick info">
    <button class="event-summary-main" type="button" aria-label="Open Calendar" @click="emit('calendar')">
      <CalendarDays :size="18" />
      <span><strong>{{ heading }}</strong>
        <small v-if="loading"><StatusMark status="running" label="Loading events…" :size="12" :font-size="10" /></small>
        <small v-else-if="error">Calendar unavailable · open Calendar to retry</small>
        <small v-else-if="event" :title="event.title">{{ event.title }}</small>
        <small v-else>No current events · browse the calendar</small>
      </span>
      <small v-if="!loading && event" class="event-summary-date">{{ ongoing.length > 1 ? `+${ongoing.length - 1} more` : dateLabel }}</small>
      <ArrowRight :size="14" />
    </button>
    <button v-if="error" type="button" class="event-summary-retry" aria-label="Retry calendar summary" @click="load"><RefreshCw :size="14" /></button>
  </section>
</template>

<style scoped>
.home-event-summary { display: flex; align-items: center; min-height: 54px; }
.event-summary-main { display: flex; align-items: center; gap: 9px; width: 100%; min-width: 0; min-height: 52px; padding: 10px 12px; color: var(--text); border: 0; background: transparent; text-align: left; cursor: pointer; }
.event-summary-main > svg { flex-shrink: 0; color: #b987df; }
.event-summary-main > span { display: grid; gap: 4px; flex: 1; min-width: 0; }
.event-summary-main strong { font-size: 11px; }
.event-summary-main small { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 10px; color: var(--muted); }
.event-summary-date { flex-shrink: 0; max-width: 70px; }
.event-summary-main:hover { background: #9d63ca0a; }
.event-summary-retry { display: grid; place-items: center; flex-shrink: 0; width: 28px; height: 28px; margin-right: 8px; color: var(--accent); border: 0; background: transparent; cursor: pointer; }
</style>
