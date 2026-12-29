<script setup lang="ts">
import { ref, onMounted, onBeforeUnmount, nextTick } from 'vue';
import { X, ShieldCheck } from '@lucide/vue';
import SwipeToast from './components/vue-bits/SwipeToast.vue';
interface Notice { id: string; title: string; description: string; error: boolean; duration: number }
const notices = ref<Notice[]>([]), layer = ref<HTMLElement | null>(null);
let observer: ResizeObserver | undefined, frame = 0, followUntil = 0, dragging = false, lastLayout = '';
const send = (payload: unknown) => window.chrome?.webview?.postMessage(payload);
function close(id: string) { send({ kind: 'close', id }); }
function sample() {
  frame = 0;
  if (!layer.value) return;
  const cards = Array.from(layer.value.querySelectorAll<HTMLElement>('.st-card')).flatMap(card => {
    const slot = card.closest<HTMLElement>('.st-slot'), rise = card.closest<HTMLElement>('.st-rise');
    if (!slot || !rise || Number(getComputedStyle(rise).opacity) < 0.01) return [];
    const rect = card.getBoundingClientRect(), clip = slot.getBoundingClientRect();
    if (rect.width < 1 || rect.height < 1 || clip.height < 1) return [];
    const round = (value: number) => Math.round(value * 10) / 10;
    return [{ x: round(rect.x), y: round(rect.y), width: round(rect.width), height: round(rect.height),
      radius: parseFloat(getComputedStyle(card).borderTopLeftRadius) || 0,
      clipX: round(clip.x), clipY: round(clip.y), clipWidth: round(clip.width), clipHeight: round(clip.height) }];
  });
  const layout = JSON.stringify({ kind: 'layout', viewportWidth: window.innerWidth,
    height: Math.ceil(layer.value.getBoundingClientRect().height), cards });
  if (layout !== lastLayout) { lastLayout = layout; window.chrome?.webview?.postMessage(JSON.parse(layout)); }
  // Geometry changes during entry, collapse and dragging; the fuse needs no native updates.
  if (dragging || performance.now() < followUntil) frame = requestAnimationFrame(sample);
}
function track() { followUntil = performance.now() + 700; if (!frame) frame = requestAnimationFrame(sample); }
function pointerDown() { dragging = true; track(); }
function pointerUp() { dragging = false; track(); }
function receive(event: MessageEvent) {
  const data = event.data;
  if (data?.kind !== 'notices' || !Array.isArray(data.notices)) return;
  notices.value = data.notices.slice(0, 2); void nextTick(() => { sample(); track(); });
}
onMounted(() => {
  window.chrome?.webview?.addEventListener('message', receive);
  observer = new ResizeObserver(track); if (layer.value) observer.observe(layer.value);
  window.addEventListener('pointerup', pointerUp); window.addEventListener('pointercancel', pointerUp);
  send({ kind: 'ready' });
});
onBeforeUnmount(() => {
  observer?.disconnect(); cancelAnimationFrame(frame);
  window.removeEventListener('pointerup', pointerUp); window.removeEventListener('pointercancel', pointerUp);
});
</script>
<template><div ref="layer" class="native-notice-stack" @pointerdown="pointerDown" @lostpointercapture="pointerUp"><SwipeToast v-for="notice in notices" :key="notice.id" :title="notice.title" :description="notice.description" :role="notice.error?'alert':'status'" :duration="notice.duration" inline close-button background="var(--surface-2)" color="var(--text)" :fuse-color="notice.error?'#e25e6d':'var(--accent)'" @close="close(notice.id)"><template #icon><X v-if="notice.error" :size="18"/><ShieldCheck v-else :size="18"/></template></SwipeToast></div></template>
<style>.notification-document,.notification-document body,.notification-document #app{background:transparent!important}.native-notice-stack{display:grid;gap:6px;padding:6px;width:100%;box-sizing:border-box}</style>
