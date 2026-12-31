<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch, type Component } from "vue";
import { CirclePlus, Cpu, Gauge, MemoryStick, Monitor, Pencil, Settings, Users, X } from "@lucide/vue";
import { bridge } from "../bridge";
import type { ClientSnapshot } from "../stores/app";

const props = defineProps<{
  kind: "client" | "create" | "metrics";
  anchor: HTMLElement;
  session?: ClientSnapshot;
  canCreate: boolean;
  canClose: boolean;
  nativeOverlay: boolean;
  focusMenu?: boolean;
  performance?: { boosting?: boolean; memoryBusy?: boolean; canReclaimMemory?: boolean };
}>();
const emit = defineEmits<{
  close: [restoreFocus?: boolean];
  enter: [];
  leave: [];
  action: [value: { action: string; name?: string }];
  error: [];
}>();
const panel = ref<HTMLElement>();
const nameInput = ref<HTMLInputElement>();
const editing = ref(false);
const name = ref("");
const ready = ref(false);
const position = ref({ left: "8px", top: "8px" });
let disposed = false;
let positionGeneration = 0;
interface Item { label: string; action: string; icon: Component; disabled?: boolean; danger?: boolean }
const items = computed<Item[]>(() => {
  if (props.kind === "metrics") return [
    { label: "Optimize supporter rendering", action: "optimize", icon: Gauge },
    { label: "Reclaim unused process memory", action: "reclaim", icon: MemoryStick,
      disabled: props.performance?.memoryBusy || props.performance?.canReclaimMemory === false },
    { label: props.performance?.boosting ? "End CPU priority boost" : "Boost CPU priority for 30 seconds",
      action: props.performance?.boosting ? "endBoost" : "boost", icon: Cpu }
  ];
  if (props.kind === "create") return [
    { label: "Open new client", action: "create", icon: CirclePlus, disabled: !props.canCreate },
    { label: "Client limits and override settings", action: "settings", icon: Settings }
  ];
  return [
    { label: "Open client", action: "open", icon: Monitor, disabled: props.session?.supportControlled },
    { label: "Edit client name", action: "edit", icon: Pencil, disabled: props.session?.supportControlled },
    { label: props.session?.supportControlled ? "Pause Legionnaire support" : "Set as Legionnaire supporter",
      action: "support", icon: Users },
    { label: "Close client", action: "close", icon: X, disabled: !props.canClose || props.session?.supportControlled, danger: true }
  ];
});

async function place() {
  const generation = ++positionGeneration;
  await nextTick();
  if (disposed || !panel.value || !props.anchor.isConnected) return;
  const anchor = props.anchor.getBoundingClientRect();
  const bounds = panel.value.getBoundingClientRect();
  const left = Math.max(8, Math.min(anchor.left, window.innerWidth - bounds.width - 8));
  const top = Math.max(8, anchor.top - bounds.height);
  position.value = { left: `${left}px`, top: `${top}px` };
  try {
    if (props.nativeOverlay) await bridge.request("ui.footerOverlay", { visible: true, x: left, y: top,
      width: bounds.width, height: bounds.height, viewportWidth: window.innerWidth, viewportHeight: window.innerHeight });
    if (!disposed && generation === positionGeneration) {
      ready.value = true;
      if (props.focusMenu && !editing.value) {
        await nextTick();
        panel.value?.querySelector<HTMLButtonElement>('[role="menuitem"]:not(:disabled)')?.focus();
      }
    }
  } catch { if (!disposed) { emit("error"); emit("close"); } }
}

async function select(item: Item) {
  if (item.disabled) return;
  if (item.action === "edit") {
    name.value = props.session?.title ?? "";
    editing.value = true;
    await place();
    nameInput.value?.focus(); nameInput.value?.select();
  } else emit("action", { action: item.action });
}
function onPointerDown(event: PointerEvent) {
  const target = event.target as Node;
  if (!panel.value?.contains(target) && !props.anchor.contains(target)) emit("close");
}
function close() { emit("close"); }
function keydown(event: KeyboardEvent) {
  if (event.key === "Tab") { emit("close", true); return; }
  if (event.key === "Escape") { event.preventDefault(); event.stopPropagation(); emit("close", true); }
  if (!["ArrowDown", "ArrowUp", "Home", "End"].includes(event.key) || editing.value) return;
  event.preventDefault();
  const buttons = Array.from(panel.value?.querySelectorAll<HTMLButtonElement>('[role="menuitem"]:not(:disabled)') ?? []);
  const current = buttons.indexOf(document.activeElement as HTMLButtonElement);
  const index = event.key === "Home" ? 0 : event.key === "End" ? buttons.length - 1
    : (current + (event.key === "ArrowDown" ? 1 : -1) + buttons.length) % buttons.length;
  buttons[index]?.focus();
}
// Snapshots replace the session object on every metrics update. Watch the
// individual identity values so those updates do not hide/reposition the menu.
watch([() => props.kind, () => props.session?.id, () => props.anchor], () => { editing.value = false; ready.value = false; void place(); });
onMounted(() => {
  void place();
  document.addEventListener("pointerdown", onPointerDown, true);
  document.addEventListener("scroll", close, true);
  window.addEventListener("resize", close);
  window.addEventListener("blur", close);
});
onBeforeUnmount(() => {
  disposed = true;
  document.removeEventListener("pointerdown", onPointerDown, true);
  document.removeEventListener("scroll", close, true);
  window.removeEventListener("resize", close);
  window.removeEventListener("blur", close);
  if (props.nativeOverlay) void bridge.request("ui.footerOverlay", { visible: false }).catch(() => undefined);
});
</script>

<template>
  <Teleport to="body">
    <section ref="panel" class="footer-popover" :class="{ ready }" :style="position"
      :role="editing ? 'dialog' : 'menu'" :aria-label="editing ? 'Edit client name' : kind === 'metrics' ? 'Performance actions' : kind === 'create' ? 'New client actions' : 'Client actions'"
      @mouseenter="emit('enter')" @mouseleave="emit('leave')" @focusin="emit('enter')" @keydown="keydown" @contextmenu.prevent>
      <form v-if="editing" @submit.prevent="emit('action', { action: 'rename', name: name.trim() })">
        <label>Client name<input ref="nameInput" v-model="name" aria-label="Client name" required maxlength="60" autocomplete="off" /></label>
        <div class="footer-rename-actions"><button type="button" @click="emit('close', true)">Cancel</button><button type="submit" :disabled="!name.trim()">Save</button></div>
      </form>
      <template v-else>
        <small class="footer-menu-heading">{{ kind === 'metrics' ? 'Grimoire + WebView2' : kind === 'create' ? 'Clients' : session?.title }}</small>
        <button v-for="item in items" :key="item.action" type="button" role="menuitem" :class="{ danger: item.danger }"
          :disabled="item.disabled" @click="select(item)"><component :is="item.icon" :size="14" /><span>{{ item.label }}</span></button>
      </template>
    </section>
  </Teleport>
</template>

<style scoped>
.footer-popover { position: fixed; z-index: 1200; visibility: hidden; width: 276px; max-width: calc(100vw - 16px); max-height: min(420px, calc(100vh - 70px)); padding: 5px 5px 7px; overflow: auto; color: var(--text); background: var(--surface-2); border: 1px solid #634280; border-radius: 8px; box-shadow: 0 -5px 22px #0006; font: 11px "Segoe UI", sans-serif; }
.footer-popover.ready { visibility: visible; }
.footer-menu-heading { display: block; padding: 4px 7px 7px; overflow: hidden; color: var(--muted); text-overflow: ellipsis; white-space: nowrap; font-size: 10px; }
button { display: flex; align-items: center; gap: 8px; width: 100%; min-height: 29px; padding: 5px 7px; color: #d6b0f4; text-align: left; border: 0; border-radius: 4px; background: transparent; cursor: pointer; }
button:hover, button:focus-visible { background: var(--surface-3); color: var(--text); }
button:disabled { opacity: .4; cursor: not-allowed; }
button.danger { margin-top: 4px; border-top: 1px solid var(--border); border-radius: 0 0 4px 4px; color: var(--danger); }
button svg { flex-shrink: 0; }
form { padding: 5px; }
label { display: grid; gap: 7px; color: var(--muted); }
input { width: 100%; padding: 7px; border: 1px solid var(--border); border-radius: 4px; background: var(--surface-1); color: var(--text); font: inherit; }
.footer-rename-actions { display: flex; justify-content: flex-end; gap: 5px; margin-top: 7px; }
.footer-rename-actions button { width: auto; }
</style>
