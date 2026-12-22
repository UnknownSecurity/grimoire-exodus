<script setup lang="ts">
import {
  animate,
  motion,
  motionValue,
  useReducedMotion,
  useSpring,
  useTransform,
  useVelocity,
  type AnimationPlaybackControls,
  type MotionValue
} from 'motion-v';
import { computed, nextTick, onUnmounted, ref, useId, watch, type CSSProperties } from 'vue';

interface SquishSwitchProps {
  checked?: boolean;
  defaultChecked?: boolean;
  label?: string;
  disabled?: boolean;
  trackColor?: string;
  trackOnColor?: string;
  thumbColor?: string;
  thumbOnColor?: string;
  width?: number;
  height?: number;
  radius?: number;
  speed?: number;
  stretch?: number;
  hoverScale?: number;
  colorDuration?: number;
  ariaLabel?: string;
  className?: string;
  id?: string;
}

interface Grip {
  id: number;
  grab: number | null;
  moved: boolean;
  startX: number;
  onAtPress: boolean;
  slop: number;
}

const clamp = (value: number, min: number, max: number) => Math.min(max, Math.max(min, value));

const FLOW_SPRING = { stiffness: 320, damping: 40, mass: 0.6 };
const SWELL_SPRING = { stiffness: 520, damping: 34, mass: 0.6 };
const MAX_STRETCH = 0.4;
const STRETCH_SPEED = 600;
const TAP_SLOP = { fine: 4, coarse: 8 };

const props = withDefaults(defineProps<SquishSwitchProps>(), {
  checked: undefined,
  defaultChecked: false,
  label: '',
  disabled: false,
  trackColor: 'var(--surface-3)',
  trackOnColor: 'var(--accent)',
  thumbColor: 'var(--muted)',
  thumbOnColor: '#ffffff',
  width: 44,
  height: 24,
  radius: 12,
  speed: 50,
  stretch: 14,
  hoverScale: 1.01,
  colorDuration: 140,
  ariaLabel: undefined,
  className: '',
  id: undefined
});

const emit = defineEmits<{ change: [checked: boolean] }>();

const reduce = useReducedMotion();
const inset = computed(() => Math.max(3, Math.round(props.height * 0.11)));
const thumb = computed(() => props.height - inset.value * 2);
const min = computed(() => inset.value);
const max = computed(() => props.width - inset.value - thumb.value);
const mid = computed(() => (min.value + max.value) / 2);
const trackRadius = computed(() => Math.min(props.radius, props.height / 2));
const thumbRadius = computed(() => Math.max(2, trackRadius.value - inset.value));

const isControlled = computed(() => props.checked !== undefined);
const inner = ref(props.defaultChecked);
const on = computed(() => (isControlled.value ? !!props.checked : inner.value));
const dragging = ref(false);
const trackRef = ref<HTMLSpanElement | null>(null);
let grip: Grip | null = null;
let onNow = on.value;
let skipClick = false;
let skipTimer: ReturnType<typeof setTimeout> | undefined;
let controls: AnimationPlaybackControls | null = null;
const buttonRef = ref<HTMLButtonElement | null>(null);
const locked = () => props.disabled || buttonRef.value?.matches(':disabled') === true;
const autoId = useId();
const buttonId = computed(() => props.id ?? autoId);

const x = motionValue(on.value ? max.value : min.value);
const flow = useSpring(useVelocity(x), FLOW_SPRING);
const swell = useSpring(1, SWELL_SPRING);
const stretchOf = (v: number) => {
  const gain = reduce.value ? 0 : clamp(props.stretch, 0, 100) / 100;
  return 1 + Math.min(MAX_STRETCH, Math.abs(v) / STRETCH_SPEED) * gain;
};
const scaleX = useTransform([flow, swell] as MotionValue<number>[], ([v, h]: number[]) => stretchOf(v) * h);
const scaleY = useTransform([flow, swell] as MotionValue<number>[], ([v, h]: number[]) => h / stretchOf(v));

const commit = (next: boolean) => {
  if (locked() || next === onNow) return;
  onNow = next;
  if (!isControlled.value) inner.value = next;
  emit('change', next);
  // A controlled parent can defer or decline a change (for example, a dialog).
  // Reconcile even when its checked prop remains unchanged.
  if (isControlled.value) void nextTick(() => { onNow = on.value; });
};

watch(on, v => (onNow = v));
watch(
  [on, dragging, min, max, () => props.speed, reduce],
  () => {
    if (dragging.value) return;
    controls?.stop();
    const target = on.value ? max.value : min.value;
    if (reduce.value) {
      flow.jump(0);
      swell.jump(1);
      x.jump(target);
      return;
    }
    controls = animate(x, target, {
      type: 'spring',
      stiffness: 170 - (50 - clamp(props.speed, 0, 100)) * 1.1,
      damping: 21.5,
      mass: 0.9,
      restDelta: 0.001,
      restSpeed: 0.01
    });
  },
  { flush: 'post' }
);
onUnmounted(() => {
  controls?.stop();
  x.stop(); flow.stop(); swell.stop(); scaleX.stop(); scaleY.stop();
  clearTimeout(skipTimer);
});

const localX = (clientX: number) => {
  const el = trackRef.value;
  if (!el) return 0;
  const rect = el.getBoundingClientRect();
  const scale = rect.width / (el.offsetWidth || rect.width) || 1;
  return (clientX - rect.left) / scale;
};
const down = (e: PointerEvent) => {
  if (locked() || grip || e.button !== 0) return;
  grip = {
    id: e.pointerId,
    grab: null,
    moved: false,
    startX: e.clientX,
    onAtPress: onNow,
    slop: e.pointerType === 'touch' ? TAP_SLOP.coarse : TAP_SLOP.fine
  };
  try {
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
  } catch {
    // capture unavailable
  }
  dragging.value = true;
};
const move = (e: PointerEvent) => {
  const g = grip;
  if (!g || g.id !== e.pointerId) return;
  const lx = localX(e.clientX);
  if (g.grab === null) {
    g.grab = lx - x.get();
    return;
  }
  if (!g.moved && Math.abs(e.clientX - g.startX) > g.slop) g.moved = true;
  if (!g.moved) return;
  const nx = clamp(lx - g.grab, min.value, max.value);
  x.set(nx);
  commit(nx > mid.value);
};
const up = (pointerId: number, target: HTMLElement, cancelled: boolean) => {
  const g = grip;
  if (!g || g.id !== pointerId) return;
  grip = null;
  try {
    target.releasePointerCapture(pointerId);
  } catch {
    // already released
  }
  if (cancelled) commit(g.onAtPress);
  else if (!g.moved) commit(!onNow);
  skipClick = true;
  skipTimer = setTimeout(() => {
    skipClick = false;
  }, 0);
  dragging.value = false;
};
const onKeyDown = (e: KeyboardEvent) => {
  if (e.key === 'Escape' && grip) up(grip.id, e.currentTarget as HTMLElement, true);
};
const click = () => {
  if (skipClick) {
    skipClick = false;
    return;
  }
  if (!locked()) commit(!onNow);
};
const onEnter = (e: PointerEvent) => {
  if (e.pointerType === 'mouse' && !locked() && !reduce.value) swell.set(props.hoverScale);
};

const buttonStyle = computed(
  () =>
    ({
      '--ss-w': `${props.width}px`,
      '--ss-h': `${props.height}px`,
      '--ss-inset': `${inset.value}px`,
      '--ss-thumb': `${thumb.value}px`,
      '--ss-r': `${trackRadius.value}px`,
      '--ss-thumb-r': `${thumbRadius.value}px`,
      '--ss-track': props.trackColor,
      '--ss-track-on': props.trackOnColor,
      '--ss-thumb-color': props.thumbColor || `color-mix(in srgb, ${props.trackOnColor} 19%, ${props.trackColor})`,
      '--ss-thumb-on': props.thumbOnColor || props.trackColor,
      '--ss-fade': `${props.colorDuration}ms`
    }) as CSSProperties
);
</script>

<template>
  <span class="squish-switch" :class="className">
    <button
      ref="buttonRef"
      :id="buttonId"
      :disabled="disabled"
      type="button"
      role="switch"
      :aria-checked="on"
      :aria-disabled="disabled || undefined"
      :aria-label="ariaLabel"
      class="squish-switch-control"
      :data-on="on ? '' : undefined"
      :data-held="dragging ? '' : undefined"
      :style="buttonStyle"
      @pointerdown="down"
      @pointermove="move"
      @pointerup="up($event.pointerId, $event.currentTarget as HTMLElement, false)"
      @pointercancel="up($event.pointerId, $event.currentTarget as HTMLElement, true)"
      @pointerenter="onEnter"
      @pointerleave="swell.set(1)"
      @keydown="onKeyDown"
      @click="click"
    >
      <span
        ref="trackRef"
        class="squish-switch-track"
      >
        <motion.span
          class="squish-switch-thumb"
          aria-hidden="true"
          :style="{ x, scaleX, scaleY }"
        />
      </span>
    </button>
    <label v-if="label" :for="buttonId" class="squish-switch-label">{{ label }}</label>
  </span>
</template>


<style scoped>
/* Source component adapted to the shell tokens and non-Tailwind styles. */
.squish-switch { display: inline-flex; align-items: center; gap: 10px; flex-shrink: 0; vertical-align: middle; }
.squish-switch-control { display: inline-block; position: relative; width: var(--ss-w); height: var(--ss-h); margin: 0; padding: 0; border: 0; background: transparent; border-radius: var(--ss-r); cursor: pointer; touch-action: pan-y; user-select: none; -webkit-tap-highlight-color: transparent; }
.squish-switch-control::after { content: ''; position: absolute; inset: -4px; }
.squish-switch-control:focus-visible { outline: 2px solid var(--accent-strong); outline-offset: 4px; }
.squish-switch-control:disabled { opacity: .45; cursor: not-allowed; }
.squish-switch-control[data-held] { cursor: grabbing; }
.squish-switch-track { display: block; position: relative; width: var(--ss-w); height: var(--ss-h); border-radius: var(--ss-r); background: var(--ss-track); box-shadow: inset 0 0 0 1px var(--border); transition: background-color var(--ss-fade) ease; }
.squish-switch-thumb { position: absolute; left: 0; top: var(--ss-inset); width: var(--ss-thumb); height: var(--ss-thumb); border-radius: var(--ss-thumb-r); background: var(--ss-thumb-color); transition: background-color var(--ss-fade) ease; }
.squish-switch-control[data-on] .squish-switch-track { background: var(--ss-track-on); }
.squish-switch-control[data-on] .squish-switch-thumb { background: var(--ss-thumb-on); }
.squish-switch-label { cursor: pointer; user-select: none; }
@media (prefers-reduced-motion: reduce) { .squish-switch-track, .squish-switch-thumb { transition: none; } }
</style>
