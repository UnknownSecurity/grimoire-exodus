<script setup lang="ts">
// Adapted from the Vue Bits SwipeToast component supplied for this integration.
import { X } from '@lucide/vue';
import { animate, motionValue, useReducedMotion } from 'motion-v';
import { onMounted, onUnmounted, ref, useSlots, watch, type CSSProperties } from 'vue';

export type SwipeToastCloseReason = 'timeout' | 'swipe' | 'action' | 'close' | 'escape' | 'programmatic';
export type SwipeToastFuse = 'bottom' | 'top' | 'none';
export type SwipeToastPhase = 'open' | 'closing' | 'gone';

interface SwipeToastProps {
  role?: 'status' | 'alert';
  title?: string;
  description?: string;
  actionLabel?: string;
  open?: boolean;
  background?: string;
  color?: string;
  fuseColor?: string;
  width?: number;
  radius?: number;
  slideMs?: number;
  settleBounce?: number;
  swipeDistance?: number;
  duration?: number;
  fuse?: SwipeToastFuse;
  pauseOnHover?: boolean;
  closeButton?: boolean;
  inline?: boolean;
  dismissible?: boolean;
  className?: string;
}

type Sample = [number, number];

interface Drag {
  id: number;
  startY: number;
  grab: number | null;
  moved: boolean;
  hist: Sample[];
}

const EASE_OUT: [number, number, number, number] = [0.23, 1, 0.32, 1];
const FLICK = 0.11;
const DEAD_ZONE = 3;
const RESIST_PX = 24;
const COLLAPSE_MS = 200;
const EXIT = 0.7;
const BURN = [{ transform: 'scaleX(1)' }, { transform: 'scaleX(0)' }];
const HAS_STARTING_STYLE = typeof window !== 'undefined' && 'CSSStartingStyleRule' in window;

const rubberband = (over: number, dim: number, c = 0.55) => (over * dim * c) / (dim + c * Math.abs(over));
const velocityOf = (hist: Sample[]) => {
  if (hist.length < 2) return 0;
  const [t0, y0] = hist[0];
  const [t1, y1] = hist[hist.length - 1];
  return performance.now() - t1 > 100 ? 0 : (y1 - y0) / Math.max(1, t1 - t0);
};

const props = withDefaults(defineProps<SwipeToastProps>(), {
  role: 'status',
  title: '',
  description: '',
  actionLabel: '',
  open: true,
  background: '#27272a',
  color: '#f5f5f5',
  fuseColor: '#f5a524',
  width: 356,
  radius: 12,
  slideMs: 400,
  settleBounce: 0.2,
  swipeDistance: 40,
  duration: 4000,
  fuse: 'bottom',
  pauseOnHover: true,
  closeButton: false,
  inline: false,
  dismissible: true,
  className: ''
});

const emit = defineEmits<{ action: []; close: [reason: SwipeToastCloseReason] }>();

const slots = useSlots();
const reduce = useReducedMotion();
const phase = ref<SwipeToastPhase>('open');
const instant = ref(false);
const mounted = ref(HAS_STARTING_STYLE);
const cardRef = ref<HTMLDivElement | null>(null);
const fuseRef = ref<HTMLElement | null>(null);

let anim: Animation | null = null;
let drag: Drag | null = null;
const flags = { hover: false, interacting: false, focus: false, hidden: document.hidden };
let lastInput: 'pointer' | 'keyboard' = 'pointer';
let pendingClose: SwipeToastCloseReason | null = null;
let closeTimer: ReturnType<typeof setTimeout> | undefined;
let leaving = false;
let disposed = false;
let frame = 0;
const offs: (() => void)[] = [];

// post watchers need the refs, so they wait for this flag instead of running immediately
const refsReady = ref(false);
const y = motionValue(0);
const fade = motionValue(1);

const syncFuse = () => {
  const a = anim;
  if (!a) return;
  if (flags.hover || flags.interacting || flags.focus || flags.hidden) a.pause();
  else if (a.playState === 'paused') a.play();
};
const finish = (why: SwipeToastCloseReason) => {
  if (disposed) return;
  phase.value = 'gone';
  leaving = false;
  if (props.inline) closeTimer = setTimeout(() => emit('close', why), COLLAPSE_MS);
  else emit('close', why);
};
const close = (why: SwipeToastCloseReason) => {
  if (phase.value !== 'open' || leaving) return;
  if (drag) {
    pendingClose = why;
    return;
  }
  anim?.pause();
  const now = reduce.value || why === 'escape' || ((why === 'action' || why === 'close') && lastInput === 'keyboard');
  instant.value = now;
  phase.value = 'closing';
  clearTimeout(closeTimer);
  closeTimer = setTimeout(() => finish(why), now ? 0 : props.slideMs * EXIT + 60);
};
const rescue = () => {
  clearTimeout(closeTimer);
  instant.value = false;
  y.set(0);
  fade.set(1);
  phase.value = 'open';
};

watch(
  () => props.open,
  open => {
    if (!open) close('programmatic');
    else if (phase.value !== 'open') rescue();
  },
  { immediate: true }
);
watch(
  [phase, () => props.duration, refsReady],
  (_v, _o, onCleanup) => {
    if (phase.value !== 'open' || props.duration <= 0 || !fuseRef.value) return;
    anim?.cancel();
    const a = fuseRef.value.animate(BURN, { duration: props.duration, easing: 'linear', fill: 'forwards' });
    a.onfinish = () => close('timeout');
    anim = a;
    syncFuse();
    onCleanup(() => {
      a.onfinish = null;
      a.cancel();
    });
  },
  { flush: 'post' }
);
watch(
  () => props.pauseOnHover,
  on => {
    if (!on) {
      flags.hover = false;
      syncFuse();
    }
  }
);

onMounted(() => {
  refsReady.value = true;
  if (!HAS_STARTING_STYLE) frame = requestAnimationFrame(() => (mounted.value = true));
  // the card's transform and opacity are written by hand so a drag never triggers a Vue render
  offs.push(
    y.on('change', v => {
      if (cardRef.value) cardRef.value.style.transform = `translateY(${v}px)`;
    }),
    fade.on('change', v => {
      if (cardRef.value) cardRef.value.style.opacity = String(v);
    })
  );
  const onVisibility = () => {
    flags.hidden = document.hidden;
    syncFuse();
  };
  document.addEventListener('visibilitychange', onVisibility);
  offs.push(() => document.removeEventListener('visibilitychange', onVisibility));
});
onUnmounted(() => {
  disposed = true;
  cancelAnimationFrame(frame);
  clearTimeout(closeTimer);
  anim?.cancel();
  offs.forEach(off => off());
  y.stop();
  fade.stop();
});

const swipeOut = (dy: number, v: number) => {
  anim?.pause();
  leaving = true;
  pendingClose = null;
  if (!reduce.value && cardRef.value) {
    animate(y, dy + cardRef.value.offsetHeight, { type: 'spring', duration: 0.3, bounce: 0, velocity: v * 1000 });
  }
  animate(fade, 0, { duration: 0.2, ease: EASE_OUT }).then(() => finish('swipe'));
};
const onPointerDown = (e: PointerEvent) => {
  lastInput = 'pointer';
  if (e.button !== 0 || !props.dismissible || drag || leaving || (e.target as HTMLElement).closest('button')) return;
  if (phase.value === 'closing') rescue();
  try {
    cardRef.value?.setPointerCapture(e.pointerId);
  } catch {
    // capture unavailable
  }
  y.stop();
  drag = { id: e.pointerId, startY: e.clientY, grab: null, moved: false, hist: [[performance.now(), y.get()]] };
  flags.interacting = true;
  syncFuse();
};
const onPointerMove = (e: PointerEvent) => {
  const d = drag;
  if (!d || d.id !== e.pointerId) return;
  if (d.grab === null) {
    if (Math.abs(e.clientY - d.startY) < DEAD_ZONE) return;
    d.grab = e.clientY - y.get();
    if (cardRef.value) cardRef.value.dataset.swiping = '';
  }
  const raw = e.clientY - d.grab;
  const next = raw >= 0 ? raw : rubberband(raw, RESIST_PX);
  y.set(next);
  d.moved = true;
  d.hist.push([performance.now(), next]);
  if (d.hist.length > 4) d.hist.shift();
};
const onPointerUp = (e: PointerEvent) => {
  const d = drag;
  if (!d || d.id !== e.pointerId) return;
  drag = null;
  if (cardRef.value) delete cardRef.value.dataset.swiping;
  try {
    cardRef.value?.releasePointerCapture(e.pointerId);
  } catch {
    // already released
  }
  flags.interacting = false;
  const dy = y.get();
  const v = velocityOf(d.hist);
  if (e.type !== 'pointercancel' && dy > 0 && (v > FLICK || (dy >= props.swipeDistance && v >= 0))) {
    swipeOut(dy, v);
    return;
  }
  if (d.moved) {
    animate(
      y,
      0,
      reduce.value
        ? { duration: 0.2, ease: EASE_OUT }
        : { type: 'spring', duration: 0.5, bounce: props.settleBounce, velocity: v * 1000 }
    );
  }
  const queued = pendingClose;
  pendingClose = null;
  if (queued) close(queued);
  else syncFuse();
};
const onPointerEnter = (e: PointerEvent) => {
  if (props.pauseOnHover && e.pointerType === 'mouse') {
    flags.hover = true;
    syncFuse();
  }
};
const onPointerLeave = (e: PointerEvent) => {
  if (e.pointerType === 'mouse') {
    flags.hover = false;
    syncFuse();
  }
};
const onFocusIn = () => {
  flags.focus = true;
  syncFuse();
};
const onFocusOut = (e: FocusEvent) => {
  if (!(e.currentTarget as HTMLElement).contains(e.relatedTarget as Node | null)) {
    flags.focus = false;
    syncFuse();
  }
};
const onKeyDown = (e: KeyboardEvent) => {
  if (e.key === 'Enter' || e.key === ' ') lastInput = 'keyboard';
  if (e.key === 'Escape' && props.dismissible) {
    e.stopPropagation();
    close('escape');
  }
};
const onAction = () => {
  emit('action');
  close('action');
};

const rootStyle = () =>
  ({
    '--st-bg': props.background,
    '--st-ink': props.color,
    '--st-fuse': props.fuseColor,
    '--st-w': `${props.width}px`,
    '--st-radius': `${props.radius}px`,
    '--st-slide': `${props.slideMs}ms`
  }) as CSSProperties;
</script>

<template>
  <div class="swipe-toast" :class="className" :data-phase="phase" :data-inline="inline" :data-fuse="duration > 0 ? fuse : 'none'"
    :data-dismissible="dismissible" :data-instant="instant || undefined" :data-mounted="mounted" :style="rootStyle()">
    <div class="st-slot"><div class="st-rise">
      <div ref="cardRef" class="st-card" :role="role" :aria-live="role === 'alert' ? 'assertive' : 'polite'" aria-atomic="true" tabindex="0"
        @pointerdown="onPointerDown" @pointermove="onPointerMove" @pointerup="onPointerUp" @pointercancel="onPointerUp"
        @pointerenter="onPointerEnter" @pointerleave="onPointerLeave" @focusin="onFocusIn" @focusout="onFocusOut" @keydown="onKeyDown">
        <span v-if="slots.icon" class="st-icon" aria-hidden="true"><slot name="icon" /></span>
        <span class="st-text"><strong>{{ title }}</strong><span v-if="description">{{ description }}</span></span>
        <button v-if="actionLabel" class="st-action" type="button" @click="onAction">{{ actionLabel }}</button>
        <button v-if="closeButton" class="st-close" type="button" aria-label="Close notification" @click="close('close')"><X :size="14" /></button>
        <i ref="fuseRef" class="st-fuse" aria-hidden="true" />
      </div>
    </div></div>
  </div>
</template>

<style scoped>
.swipe-toast { position:fixed; right:24px; bottom:calc(40px + env(safe-area-inset-bottom,0px)); z-index:1000; display:grid; grid-template-rows:1fr; width:min(var(--st-w),calc(100vw - 32px)); color:var(--st-ink); font-size:12px; line-height:1.4; }
.swipe-toast[data-inline="true"] { position:static; width:min(var(--st-w),100%); transition:grid-template-rows var(--st-slide) cubic-bezier(.23,1,.32,1); }
.st-slot { min-height:0; overflow:hidden; }
.st-rise { padding:2px; opacity:1; transform:translateY(0); transition:transform var(--st-slide) cubic-bezier(.23,1,.32,1),opacity calc(var(--st-slide)*.6) ease; }
.st-card { position:relative; display:flex; align-items:center; gap:9px; padding:12px; overflow:hidden; border:1px solid color-mix(in srgb,var(--st-ink) 16%,transparent); border-radius:var(--st-radius); background:var(--st-bg); box-shadow:0 4px 12px #0002; cursor:grab; touch-action:none; user-select:none; -webkit-tap-highlight-color:transparent; }
.st-card[data-swiping] { cursor:grabbing; } [data-dismissible="false"] .st-card { cursor:default; touch-action:auto; }
.st-icon { display:inline-flex; flex:none; width:18px; height:18px; } .st-icon :deep(svg) { width:100%; height:100%; }
.st-text { display:flex; flex:1; flex-direction:column; min-width:0; gap:2px; overflow-wrap:anywhere; } .st-text strong { font-weight:600; } .st-text > span { color:color-mix(in srgb,var(--st-ink) 66%,transparent); }
.st-card button { flex:none; height:26px; padding:0 7px; border:0; border-radius:5px; font:inherit; cursor:pointer; transition:transform 160ms ease,background 160ms ease; }
.st-card .st-action { background:var(--st-ink); color:var(--st-bg); } .st-card .st-close { display:grid; place-items:center; width:26px; padding:0; color:inherit; background:transparent; }
.st-close:hover { background:color-mix(in srgb,var(--st-ink) 10%,transparent); } .st-card button:active { transform:scale(.97); }
.st-card:focus-visible, .st-card button:focus-visible { outline:2px solid var(--st-fuse); outline-offset:-3px; }
.st-fuse { position:absolute; right:0; bottom:0; left:0; height:2px; transform-origin:left; pointer-events:none; background:linear-gradient(90deg,transparent,var(--st-fuse) 35%,var(--st-fuse) 65%,transparent); }
[data-fuse="top"] .st-fuse { top:0; bottom:auto; } [data-fuse="none"] .st-fuse { opacity:0; }
[data-mounted="false"] .st-rise, [data-phase="closing"] .st-rise, [data-phase="gone"] .st-rise { opacity:0; transform:translateY(100%); }
[data-inline="true"][data-mounted="false"], [data-inline="true"][data-phase="closing"], [data-inline="true"][data-phase="gone"] { grid-template-rows:0fr; }
[data-phase="closing"] .st-rise { transition-duration:calc(var(--st-slide)*.7); } [data-phase="gone"] .st-rise { visibility:hidden; }
[data-instant] .st-rise { transition-duration:0s; }
@starting-style { .st-rise { opacity:0; transform:translateY(100%); } [data-inline="true"] { grid-template-rows:0fr; } }
@media(prefers-reduced-motion:reduce) { .st-rise { transform:none !important; transition:opacity 100ms ease; } .swipe-toast[data-inline="true"] { transition:none; } .st-card button { transition:none; } }
</style>
