<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from "vue";
import { ArrowRight, ChevronLeft, ChevronRight, Pause, Play } from "@lucide/vue";
const emit = defineEmits<{ navigate: [section: string] }>();
const slides = [
  { label: '1.9.0', title: 'Your next workspace is taking shape.', text: 'A new Home for news, release history and the official Artix calendar, alongside a more focused Plugin Studio.', action: 'Explore releases', section: 'releases' },
  { label: 'Plugin SDK 1.1', title: 'Build your own Grimoire plugins.', text: 'Observe bots, wait for game readiness, store plugin settings, and try the Bot Run Monitor in Plugin Studio.', action: 'Open Plugin Studio', section: 'plugins' },
  { label: 'Official Artix calendar', title: 'Keep an eye on what’s coming.', text: 'Browse upcoming boosts, events and releases from the official calendar, with links back to every announcement.', action: 'View calendar', section: 'calendar' }
];
const index = ref(0), paused = ref(false), interacting = ref(false), reduced = ref(false);
const emblemUrl = "/Brand/grimoire-emblem.png";
let timer = 0;
let preference: MediaQueryList | undefined;
function motionChanged() { reduced.value = preference?.matches ?? false; }
function move(delta: number) { index.value = (index.value + delta + slides.length) % slides.length; }
onMounted(() => {
  preference = window.matchMedia('(prefers-reduced-motion: reduce)'); motionChanged(); preference.addEventListener('change', motionChanged);
  timer = window.setInterval(() => { if (!paused.value && !interacting.value && !reduced.value && !document.hidden) move(1); }, 8000);
});
onBeforeUnmount(() => { window.clearInterval(timer); preference?.removeEventListener('change', motionChanged); });
</script>
<template>
  <section class="home-hero news-carousel" aria-roledescription="carousel" aria-label="News highlights" @mouseenter="interacting = true" @mouseleave="interacting = false" @focusin="interacting = true" @focusout="interacting = false">
    <Transition name="hero-slide" mode="out-in"><div :key="index" class="hero-copy" aria-roledescription="slide" :aria-label="`${index + 1} of ${slides.length}`">
      <span class="eyebrow">{{ slides[index]!.label }}</span><h1>{{ slides[index]!.title }}</h1><p>{{ slides[index]!.text }}</p>
    </div></Transition>
    <div class="hero-emblem"><img :src="emblemUrl" alt="" /></div>
    <div class="hero-footer"><div class="hero-actions"><button class="accent-button" @click="emit('navigate', slides[index]!.section)">{{ slides[index]!.action }}<ArrowRight :size="15" /></button></div><div class="carousel-controls"><button aria-label="Previous highlight" @click="move(-1)"><ChevronLeft :size="16" /></button><button v-for="(slide, slideIndex) in slides" :key="slide.label" :aria-label="`Show ${slide.label}`" :aria-current="slideIndex === index ? 'true' : undefined" class="carousel-dot" @click="index = slideIndex"></button><button aria-label="Next highlight" @click="move(1)"><ChevronRight :size="16" /></button><button :aria-label="paused || reduced ? 'Play highlights' : 'Pause highlights'" :aria-pressed="paused || reduced" @click="paused = !(paused || reduced); reduced = false"><Play v-if="paused || reduced" :size="13" /><Pause v-else :size="13" /></button></div></div>
  </section>
</template>
