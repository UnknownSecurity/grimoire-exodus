<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { ArrowUpRight, ChevronLeft, ChevronRight, RefreshCw } from "@lucide/vue";
import { bridge } from "../bridge";
import { contentOperation, dayKey, localDay, occursOn, type CalendarEvent } from "../homeContent";
import { renderReleaseMarkdown } from "../releaseMarkdown";
import StatusMark from "./vue-bits/StatusMark.vue";

const props = defineProps<{ kind: "releases" | "calendar"; currentVersion?: string }>();
interface Release { id: string; tag: string; name: string; body: string; publishedAt: string; prerelease: boolean; url: string }
const releases = ref<Release[]>([]), events = ref<CalendarEvent[]>([]);
const loading = ref(false), error = ref(""), source = ref(""), fetchedAt = ref(""), hasMore = ref(false);
const filter = ref("All"), search = ref(""), selectedDay = ref("");
const month = ref(new Date(new Date().getFullYear(), new Date().getMonth(), 1));
const upcoming = ref(false), listLimit = ref(80);
let generation = 0;
async function load() {
  const request = ++generation;
  loading.value = true; error.value = "";
  source.value = props.kind === "releases" ? "https://github.com/UnknownSecurity/grimoire-exodus/releases" : "https://www.artix.com/calendar/";
  try {
    const result = await contentOperation<{ releases?: Release[]; events?: CalendarEvent[]; source: string; fetchedAt: string; hasMore?: boolean }>(`home.content.${props.kind}`);
    if (request !== generation) return;
    releases.value = result.releases ?? []; events.value = result.events ?? [];
    source.value = result.source; fetchedAt.value = result.fetchedAt; hasMore.value = !!result.hasMore;
  } catch (failure) { if (request === generation) error.value = failure instanceof Error ? failure.message : "Could not load this public feed."; }
  finally { if (request === generation) loading.value = false; }
}
async function open(url: string) {
  try { await bridge.request("home.content.open", { url }); }
  catch (failure) { error.value = failure instanceof Error ? failure.message : "Could not open the source."; }
}
const renderedReleases = computed(() => releases.value.map(item => ({ ...item, html: renderReleaseMarkdown(item.body) })));
const filteredReleases = computed(() => props.currentVersion !== undefined ? (() => {
  const version = props.currentVersion.replace(/^v/i, "");
  const current = renderedReleases.value.find(item => item.tag.replace(/^v/i, "") === version)
    ?? renderedReleases.value.find(item => !item.prerelease) ?? renderedReleases.value[0];
  return current ? [current] : [];
})() : renderedReleases.value.filter(item =>
  (filter.value === "All" || (filter.value === "Pre-release") === item.prerelease)
  && `${item.name} ${item.tag} ${item.body}`.toLowerCase().includes(search.value.toLowerCase())));
const filteredEvents = computed(() => events.value.filter(item => (filter.value === "All" || item.kind === filter.value)
  && item.title.toLowerCase().includes(search.value.toLowerCase())));
const days = computed(() => {
  const start = new Date(month.value); start.setDate(1 - start.getDay());
  return Array.from({ length: 42 }, (_, index) => {
    const date = new Date(start); date.setDate(start.getDate() + index);
    const key = dayKey(date), items = filteredEvents.value.filter(item => occursOn(item, key));
    return { key, number: date.getDate(), current: date.getMonth() === month.value.getMonth(), today: key === dayKey(new Date()), items };
  });
});
const shownEvents = computed(() => filteredEvents.value.filter(item => {
  if (selectedDay.value) return occursOn(item, selectedDay.value);
  if (upcoming.value) return (item.endExclusive ? item.endExclusive > dayKey(new Date()) : item.date >= dayKey(new Date()));
  const next = new Date(month.value.getFullYear(), month.value.getMonth() + 1, 1);
  return item.date < dayKey(next) && (item.endExclusive ? item.endExclusive > dayKey(month.value) : item.date >= dayKey(month.value));
}));
function moveMonth(delta: number) {
  month.value = new Date(month.value.getFullYear(), month.value.getMonth() + delta, 1);
  selectedDay.value = ""; upcoming.value = false;
}
function dateRange(item: CalendarEvent) {
  const start = localDay(item.date).toLocaleDateString(undefined, { month: "short", day: "numeric" });
  if (!item.endExclusive) return start;
  const end = localDay(item.endExclusive); end.setDate(end.getDate() - 1);
  return `${start} – ${end.toLocaleDateString(undefined, { month: "short", day: "numeric" })}`;
}
function openDescriptionLink(event: MouseEvent, releaseUrl: string) {
  const link = (event.target as Element | null)?.closest<HTMLAnchorElement>("a[data-release-link]");
  if (!link) return;
  event.preventDefault();
  const url = link.dataset.releaseLink;
  void open(url && url !== "source" ? url : releaseUrl);
}
watch(() => props.kind, () => { filter.value = "All"; search.value = ""; fetchedAt.value = ""; releases.value = []; events.value = []; void load(); });
watch([filter, search, month, selectedDay, upcoming], () => { listLimit.value = 80; });
onMounted(load);
onBeforeUnmount(() => { ++generation; });
</script>

<template>
  <section class="home-feed" :class="{ 'news-release': currentVersion !== undefined }" :aria-label="currentVersion !== undefined ? 'Release Notes' : kind === 'releases' ? 'Releases' : 'Official calendar'">
    <header class="feed-heading">
      <div><span class="eyebrow">{{ kind === 'releases' ? 'Grimoire Exodus' : 'Artix Entertainment' }}</span><component :is="currentVersion !== undefined ? 'h2' : 'h1'">{{ currentVersion !== undefined ? 'Release Notes' : kind === 'releases' ? 'Releases' : 'Calendar' }}</component><p>{{ currentVersion !== undefined ? 'Notes for this version, or the latest published release when unavailable.' : kind === 'releases' ? 'Published versions and their complete release descriptions.' : 'Official boosts, events and releases across Artix games. Dates follow the source calendar; schedules may change.' }}</p></div>
      <button class="compact-button" :disabled="loading" @click="load"><RefreshCw :size="14" :class="{ spinning: loading }" />Refresh</button>
    </header>
    <div v-if="currentVersion === undefined" class="feed-controls">
      <input v-model="search" :aria-label="`Search ${kind}`" placeholder="Search…" />
      <select v-model="filter" aria-label="Filter feed"><option v-for="option in kind === 'releases' ? ['All', 'Stable', 'Pre-release'] : ['All', 'Boost', 'Event', 'Release']" :key="option">{{ option }}</option></select>
      <button class="feed-source" @click="open(source)">{{ kind === 'releases' ? 'GitHub releases' : 'Official calendar' }}<ArrowUpRight :size="14" /></button>
    </div>
    <p v-if="loading" role="status" class="feed-message"><StatusMark status="running" label="Loading the official feed…" :size="16" :font-size="12" color="var(--muted)" /></p>
    <p v-if="error" role="alert" class="feed-message feed-error">{{ error }} Use the source link or refresh to retry.</p>
    <small v-if="fetchedAt" class="feed-updated">Fetched {{ new Date(fetchedAt).toLocaleString() }} · cached briefly to respect the source.</small>
    <template v-if="kind === 'releases'">
      <article v-for="release in filteredReleases" :key="release.id" class="release-card">
        <header><div><span class="feed-badge">{{ release.prerelease ? 'Pre-release' : 'Stable' }}</span><h2>{{ release.name || release.tag }}</h2><small>{{ release.tag }} · {{ release.publishedAt ? new Date(release.publishedAt).toLocaleDateString() : 'Date unavailable' }}</small></div><button class="compact-button" @click="open(release.url)">View release<ArrowUpRight :size="14" /></button></header>
        <div class="release-description" @click="openDescriptionLink($event, release.url)" v-html="release.html"></div>
      </article>
      <p v-if="!loading && !error && !filteredReleases.length" class="feed-message">No releases match this view.</p>
      <p v-if="hasMore && currentVersion === undefined" class="feed-message">Showing up to 1,000 published releases. Older entries are available on GitHub.</p>
    </template>
    <template v-else>
      <section class="calendar-month" aria-label="Month view">
        <header><button class="compact-button" aria-label="Previous month" @click="moveMonth(-1)"><ChevronLeft :size="16" /></button><h2>{{ month.toLocaleDateString(undefined, { month: 'long', year: 'numeric' }) }}</h2><button class="compact-button" aria-label="Next month" @click="moveMonth(1)"><ChevronRight :size="16" /></button><button class="compact-button" @click="month = new Date(new Date().getFullYear(), new Date().getMonth(), 1); selectedDay = ''; upcoming = false">Today</button></header>
        <div class="calendar-week"><span v-for="day in ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']" :key="day">{{ day }}</span></div>
        <div class="calendar-grid"><button v-for="day in days" :key="day.key" :class="{ outside: !day.current, today: day.today, selected: selectedDay === day.key }" :aria-label="`${day.key}: ${day.items.length} events`" :aria-pressed="selectedDay === day.key" @click="selectedDay = selectedDay === day.key ? '' : day.key; upcoming = false"><span>{{ day.number }}</span><small v-if="day.items.length">{{ day.items.length }} <span class="calendar-count-label">events</span></small></button></div>
      </section>
      <div class="calendar-list-heading"><h2>{{ selectedDay ? localDay(selectedDay).toLocaleDateString() : upcoming ? 'Upcoming & ongoing' : 'This month' }}</h2><button class="compact-button" @click="selectedDay = ''; upcoming = !upcoming">{{ upcoming ? 'Show month' : 'Upcoming & ongoing' }}</button></div>
      <article v-for="(event, index) in shownEvents.slice(0, listLimit)" :key="`${event.url}-${event.date}-${index}`" class="calendar-event"><span class="event-date">{{ dateRange(event) }}</span><button @click="open(event.url)">{{ event.title }}<ArrowUpRight :size="13" /></button><span class="feed-badge">{{ event.kind }}</span></article>
      <p v-if="!loading && !error && !shownEvents.length" class="feed-message">No events match this date and filter. Try another month or the official calendar.</p>
      <button v-if="shownEvents.length > listLimit" class="compact-button" @click="listLimit += 80">Show more events</button>
    </template>
  </section>
</template>

<style scoped>
.news-release { padding:16px; border:1px solid var(--border); border-radius:10px; background:var(--surface-1); }
.news-release .feed-heading h2 { margin:4px 0; font-size:18px; }
.news-release .release-description { max-height:260px; overflow:auto; }
</style>
