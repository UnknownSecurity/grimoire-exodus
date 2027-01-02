<script setup lang="ts">
import { computed, defineAsyncComponent, ref } from "vue";
import StatusMark from "./vue-bits/StatusMark.vue";

const AeroShards = defineAsyncComponent(() => import("./vue-bits/AeroShards.vue"));
const props = defineProps<{ title: string; progress: number; state: string }>();
const gpuAvailable = ref(typeof navigator !== "undefined" && "gpu" in navigator && Boolean(navigator.gpu));
const failed = computed(() => props.state === "Faulted");
const progress = computed(() => Number.isFinite(props.progress) ? Math.round(Math.max(0, Math.min(100, props.progress))) : 0);
const phase = computed(() => failed.value ? (progress.value === 100 ? "Client runtime stopped" : "Client initialization failed") : progress.value === 100
  ? "Connecting the game bridge…" : progress.value === 0 ? "Preparing your client…" : "Loading AQW…");
</script>

<template>
  <section class="client-loading" :class="{ failed }" aria-label="Client loading" :aria-busy="!failed">
    <div class="client-loading-art" aria-hidden="true">
      <AeroShards v-if="gpuAvailable" shard-color="#7942b8" accent-color="#cd9bff" placement="center"
        :count="240" :dpr="1" :speed="0.55" :depth-of-field="0.3" :glow="0.12" :grain="0.025"
        :mouse-interaction="false" :pulse-on-click="false" :hold-to-gather="false" :paused="failed"
        :on-error="() => gpuAvailable = false" />
      <div v-else class="client-shard-fallback"><i v-for="index in 16" :key="index"
        :style="{ '--shard': index, left: `${index * 37 % 100}%`, top: `${index * 23 % 95}%`, width: `${12 + index % 4 * 7}px` }"></i></div>
    </div>
    <div class="client-loading-card">
      <span class="eyebrow">Grimoire Exodus</span>
      <span aria-hidden="true"><StatusMark :status="failed ? 'failed' : 'running'"
        :progress="progress > 0 && progress < 100 ? progress / 100 : undefined" :size="54"
        color="#c995ff" error-color="#ff647c" :strike="false" /></span>
      <h2>{{ title }}</h2>
      <p role="status">{{ phase }}</p>
      <div class="client-loading-progress" role="progressbar" aria-label="AQW loading progress"
        :aria-valuenow="progress" :aria-valuemin="0" :aria-valuemax="100"><span :style="{ width: `${progress}%` }"></span></div>
      <strong class="client-loading-percent">{{ progress }}<small>%</small></strong>
      <small>{{ failed ? 'Open the client menu to choose another client.' : 'Your client will appear when initialization is complete.' }}</small>
    </div>
  </section>
</template>

<style scoped>
.client-loading { position: absolute; inset: 0; z-index: 3; display: grid; place-items: center; overflow: hidden; border-radius: inherit; color: var(--text); background: radial-gradient(ellipse at 50% 55%, #24123a, #0d0c13 72%); }
.client-loading-art { position: absolute; inset: 0; opacity: .65; pointer-events: none; }
.client-loading-card { position: relative; display: grid; justify-items: center; gap: 12px; width: min(380px, calc(100% - 36px)); padding: 26px; border: 1px solid #a268db35; border-radius: 16px; background: #0d0c16bf; box-shadow: 0 16px 65px #0006; backdrop-filter: blur(12px); text-align: center; }
.eyebrow { font-size: 9px; letter-spacing: .18em; color: #c49ae9; }
h2 { max-width: 100%; margin: 0; overflow: hidden; text-overflow: ellipsis; font-size: 18px; }
p { margin: 0; color: var(--muted); font-size: 12px; }
.client-loading-card > small { color: #9991aa; font-size: 10px; line-height: 1.5; }
.client-loading-progress { width: 100%; height: 4px; overflow: hidden; border-radius: 4px; background: #b77ae71c; }
.client-loading-progress > span { display: block; height: 100%; background: linear-gradient(90deg, #813add, #d4a6ff); transition: width 180ms ease; }
.client-loading-percent { font-size: 24px; font-weight: 500; font-variant-numeric: tabular-nums; color: #e1c5ff; }
.client-loading-percent small { margin-left: 2px; font-size: 12px; color: #ac89c9; }
.client-shard-fallback { position: absolute; inset: 0; }
.client-shard-fallback i { position: absolute; height: 70px; background: linear-gradient(145deg, #bf8bff50, #793bb80a); clip-path: polygon(0 15%, 100% 0, 70% 100%, 18% 76%); transform: rotate(calc(var(--shard) * 21deg)); animation: client-shard-float 7s ease-in-out infinite alternate; animation-delay: calc(var(--shard) * -.4s); }
@keyframes client-shard-float { to { translate: 25px -35px; rotate: 12deg; opacity: .35; } }
.failed .client-loading-percent { color: var(--danger); }
.failed .client-shard-fallback i { animation-play-state: paused; }
@media (max-height: 560px) { .client-loading-card { gap: 7px; padding: 16px 22px; } }
@media (prefers-reduced-motion: reduce) { .client-shard-fallback i { animation: none; } .client-loading-progress > span { transition: none; } }
</style>
