<script setup lang="ts">
import { animate, motionValue, useReducedMotion } from 'motion-v';
import { computed, onMounted, onUnmounted, ref, useSlots, watch, type CSSProperties } from 'vue';

export type StatusMarkStatus = 'pending' | 'running' | 'done' | 'failed' | 'cancelled';

interface StatusMarkProps {
  status?: StatusMarkStatus;
  progress?: number;
  label?: string;
  color?: string;
  doneColor?: string;
  errorColor?: string;
  size?: number;
  strokeWidth?: number;
  dashes?: number;
  fontSize?: number;
  spinDuration?: number;
  arcLength?: number;
  drawDuration?: number;
  fillOpacity?: number;
  strike?: boolean;
  strikeDelay?: number;
  className?: string;
}

const UI = { type: 'spring' as const, duration: 0.3, bounce: 0 };
const MORPH = { duration: 0.3, ease: [0.77, 0, 0.175, 1] as [number, number, number, number] };
const CHECK = 'M7.5 12.25 10.5 15.25 16.75 8.75';
const CROSS = 'M8.5 8.5 15.5 15.5M15.5 8.5 8.5 15.5';
const TEXT: Record<StatusMarkStatus, string> = {
  pending: 'Pending',
  running: 'In progress',
  done: 'Completed',
  failed: 'Failed',
  cancelled: 'Cancelled'
};
const IDLE_DASH = 0.3;

const clamp01 = (v: number) => Math.min(1, Math.max(0, v));

const props = withDefaults(defineProps<StatusMarkProps>(), {
  status: 'pending',
  progress: undefined,
  label: undefined,
  color: 'currentColor',
  doneColor: '#22c55e',
  errorColor: '#ef4444',
  size: 20,
  strokeWidth: 2,
  dashes: 8,
  fontSize: 14,
  spinDuration: 1100,
  arcLength: 0.68,
  drawDuration: 240,
  fillOpacity: 0.06,
  strike: false,
  strikeDelay: 60,
  className: ''
});

const rootRef = ref<HTMLElement | null>(null);
const inView = ref(true);
const pageVisible = ref(!document.hidden);
let observer: IntersectionObserver | undefined;
const visibilityChanged = () => { pageVisible.value = !document.hidden; };
const slots = useSlots();
const reduce = useReducedMotion();
const r = computed(() => 10 - props.strokeWidth / 2);
const C = computed(() => 2 * Math.PI * r.value);
const P = computed(() => C.value / Math.max(1, props.dashes));
const determinate = computed(
  () => props.status === 'running' && typeof props.progress === 'number' && Number.isFinite(props.progress)
);
const indeterminate = computed(() => props.status === 'running' && !determinate.value);
const solid = computed(() => props.status === 'running' || props.status === 'done' || props.status === 'failed');
const targetArc = computed(() =>
  indeterminate.value ? props.arcLength : determinate.value ? clamp01(props.progress as number) : 1
);

const mode = motionValue(solid.value ? 1 : 0);
const arc = motionValue(targetArc.value);
const travel = motionValue(0);
const ringRef = ref<SVGCircleElement | null>(null);
let gen = 0;
const offs: (() => void)[] = [];

// the ring's dashes are written by hand so the arc fuses and spins without a Vue render per frame
const writeDash = () => {
  const m = mode.get();
  const a = arc.get();
  const dash = IDLE_DASH * P.value + (a * C.value - IDLE_DASH * P.value) * m;
  const gap = (1 - IDLE_DASH) * P.value + ((1 - a) * C.value - (1 - IDLE_DASH) * P.value) * m;
  ringRef.value?.setAttribute('stroke-dasharray', `${Math.max(0, dash)} ${Math.max(0, gap)}`);
};

const sync = () => {
  const g = ++gen;
  mode.stop(); arc.stop(); travel.stop();
  if (reduce.value || !inView.value || !pageVisible.value) {
    mode.jump(solid.value ? 1 : 0);
    arc.jump(targetArc.value);
    travel.jump(0);
    return;
  }
  if (mode.get() === 0) arc.jump(targetArc.value);
  animate(mode, solid.value ? 1 : 0, MORPH);
  animate(arc, targetArc.value, UI);
  if (indeterminate.value) {
    const t0 = travel.get();
    animate(travel, [t0, t0 - C.value], { duration: props.spinDuration / 1000, ease: 'linear', repeat: Infinity });
    return;
  }
  const unit = determinate.value ? C.value : P.value;
  const to = Math.floor(travel.get() / unit) * unit;
  animate(travel, to, UI).then(() => {
    if (gen === g) travel.jump(0);
  });
};

onMounted(() => {
  document.addEventListener('visibilitychange', visibilityChanged);
  observer = new IntersectionObserver(entries => { inView.value = entries[0]?.isIntersecting ?? false; });
  if (rootRef.value) observer.observe(rootRef.value);
  writeDash();
  ringRef.value?.setAttribute('stroke-dashoffset', String(travel.get()));
  offs.push(
    mode.on('change', writeDash),
    arc.on('change', writeDash),
    travel.on('change', (v: number) => ringRef.value?.setAttribute('stroke-dashoffset', String(v)))
  );
  sync();
});
watch([C, P], writeDash, { flush: 'post' });
watch([() => props.status, determinate, targetArc, reduce, inView, pageVisible, C, P, () => props.spinDuration], sync, { flush: 'post' });
onUnmounted(() => {
  document.removeEventListener('visibilitychange', visibilityChanged);
  observer?.disconnect();
  gen += 1;
  offs.forEach(off => off());
  mode.stop();
  arc.stop();
  travel.stop();
});

const hasLabel = computed(() => (props.label !== undefined && props.label !== null) || !!slots.default);
const spoken = computed(
  () => TEXT[props.status] + (determinate.value ? `, ${Math.round(clamp01(props.progress as number) * 100)}%` : '')
);

const rootStyle = computed(
  () =>
    ({
      '--sm-size': `${props.size}px`,
      '--sm-stroke': props.strokeWidth,
      '--sm-color': props.color,
      '--sm-done': props.doneColor,
      '--sm-error': props.errorColor,
      '--sm-fill': props.fillOpacity,
      '--sm-font': `${props.fontSize}px`,
      '--sm-draw': `${props.drawDuration}ms`,
      '--sm-strike-delay': `${120 + props.strikeDelay}ms`,
      '--sm-check-delay': '120ms'
    }) as CSSProperties
);
</script>

<template>
  <span
    ref="rootRef"
    class="status-mark"
    :class="className"
    :data-status="status"
    :data-indeterminate="indeterminate ? '' : undefined"
    :data-strike="strike ? '' : undefined"
    :style="rootStyle"
  >
    <svg
      class="status-mark-icon"
      viewBox="0 0 24 24"
      :width="size"
      :height="size"
      :role="hasLabel ? undefined : 'img'"
      :aria-label="hasLabel ? undefined : spoken"
      :aria-hidden="hasLabel || undefined"
    >
      <circle
        class="status-mark-fill"
        cx="12"
        cy="12"
        :r="r"
        transform="rotate(-90 12 12)"
      />
      <circle
        ref="ringRef"
        class="status-mark-ring"
        cx="12"
        cy="12"
        :r="r"
        transform="rotate(-90 12 12)"
      />
      <path
        class="status-mark-check"
        :d="CHECK"
        pathLength="1"
      />
      <path
        class="status-mark-cross"
        :d="CROSS"
        pathLength="1"
      />
    </svg>
    <span v-if="hasLabel" class="status-mark-spoken">{{ spoken }}:&nbsp;</span>
    <span
      v-if="hasLabel"
      class="status-mark-label"
    >
      <slot>{{ label }}</slot>
      <span
        class="status-mark-strike"
        aria-hidden="true"
      />
    </span>
  </span>
</template>

<style scoped>
.status-mark { display: inline-flex; position: relative; align-items: center; vertical-align: middle; gap: calc(var(--sm-size) * .5); line-height: 1.25; }
.status-mark-icon { overflow: visible; flex-shrink: 0; color: var(--sm-color); transition: color 160ms ease; }
.status-mark[data-status=done] .status-mark-icon { color: var(--sm-done); }
.status-mark[data-status=failed] .status-mark-icon { color: var(--sm-error); }
.status-mark-fill { fill: currentColor; fill-opacity: 0; stroke: currentColor; stroke-width: var(--sm-stroke); stroke-opacity: 0; transition: fill-opacity 160ms ease, stroke-opacity 160ms ease; }
.status-mark[data-status=done] .status-mark-fill, .status-mark[data-status=failed] .status-mark-fill { fill-opacity: var(--sm-fill); }
.status-mark[data-status=running] .status-mark-fill { stroke-opacity: .2; }
.status-mark-ring { opacity: .55; fill: none; stroke-linecap: round; stroke-width: var(--sm-stroke); stroke: currentColor; transition: opacity 160ms ease; }
.status-mark[data-status=done] .status-mark-ring, .status-mark[data-status=failed] .status-mark-ring, .status-mark[data-status=running] .status-mark-ring { opacity: 1; }
.status-mark-check, .status-mark-cross { opacity: 0; fill: none; stroke: currentColor; stroke-width: var(--sm-stroke); stroke-linecap: round; stroke-linejoin: round; stroke-dasharray: 1 2; stroke-dashoffset: 1.05; transition: stroke-dashoffset var(--sm-draw) ease, opacity 160ms ease; }
.status-mark[data-status=done] .status-mark-check, .status-mark[data-status=failed] .status-mark-cross, .status-mark[data-status=cancelled] .status-mark-cross { opacity: 1; stroke-dashoffset: 0; }
.status-mark-label { position: relative; color: var(--sm-color); font-size: var(--sm-font); }
.status-mark-spoken { position: absolute; width: 1px; height: 1px; padding: 0; overflow: hidden; clip: rect(0,0,0,0); white-space: nowrap; }
.status-mark-strike { position: absolute; top: 50%; left: 0; right: 0; height: 1px; background: currentColor; transform: scaleX(0); transform-origin: left; pointer-events: none; transition: transform 200ms ease; }
.status-mark[data-status=done][data-strike] .status-mark-strike { transform: scaleX(1); }
@media (prefers-reduced-motion: reduce) { .status-mark * { transition: none; } }
</style>
