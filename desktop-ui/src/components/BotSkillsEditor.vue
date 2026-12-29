<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { ArrowDown, ArrowUp, Copy, Layers3, Plus, ShieldCheck, Trash2, Zap } from '@lucide/vue';
import { asRecord, createSkillEntry, skillKind, skillSetName, skillSummary, type BotRecord } from '../botManagerV2';

const props = defineProps<{ items: unknown[]; disabled: boolean }>();
const emit = defineEmits<{ 'update:items': [value: unknown[]] }>();
const selected = ref(0);
const entry = computed(() => asRecord(props.items[selected.value]));
const kind = computed(() => skillKind(entry.value));
const hasSet = computed(() => props.items.some(item => skillKind(item) === 2));
const slots = ['0', '1', '2', '3', '4', '5'];
const metric = computed(() => entry.value.SafeHp ? 'hp' : entry.value.SafeMp ? 'mp' : 'none');
const change = (event: Event) => (event.target as HTMLInputElement).value;

function update(value: unknown[]) { if (!props.disabled) emit('update:items', value); }
function patch(values: BotRecord) { update(props.items.map((item, index) => index === selected.value ? { ...asRecord(item), ...values } : item)); }
function addSet() {
  const next = [...props.items, createSkillEntry('', `Skill set ${props.items.filter(item => skillKind(item) === 2).length + 1}`)];
  update(next); selected.value = next.length - 1;
}
function addSkill(slot = '1') {
  if (!hasSet.value) return;
  // Keep each entry after its selected set, in the same ordered legacy list.
  let target = selected.value + 1;
  if (kind.value === 2) { while (target < props.items.length && skillKind(props.items[target]) !== 2) target++; }
  const next = [...props.items]; next.splice(target, 0, createSkillEntry(slot));
  update(next); selected.value = target;
}
function move(target: number) {
  const next = [...props.items]; const [item] = next.splice(selected.value, 1); next.splice(target, 0, item);
  update(next); selected.value = target;
}
function duplicate() {
  const next = [...props.items]; next.splice(selected.value + 1, 0, { ...entry.value });
  update(next); selected.value++;
}
function remove() { update(props.items.filter((_, index) => index !== selected.value)); selected.value = Math.max(0, selected.value - 1); }
function changeType(value: string) {
  const next = Number(value);
  patch({ Type: next, ...(next === 1 && !entry.value.SafeHp && !entry.value.SafeMp ? { SafeHp: true, SafeMp: false } : {}) });
}
watch(() => props.items.length, length => { selected.value = Math.min(selected.value, Math.max(0, length - 1)); });
</script>

<template>
  <div class="bot-v2-skills">
    <div class="bot-v2-skill-tools">
      <button :disabled="disabled" @click="addSet"><Layers3 :size="14" />Add set</button>
      <button :disabled="disabled || !hasSet" @click="addSkill()"><Plus :size="14" />Add skill</button>
      <span>Quick add slot</span><button v-for="slot in slots" :key="slot" :aria-label="`Add skill slot ${slot}`" :disabled="disabled || !hasSet" @click="addSkill(slot)">{{ slot }}</button>
    </div>
    <div class="bot-v2-skill-layout">
      <div class="bot-v2-skill-sequence" aria-label="Skill rotation">
        <div v-if="!items.length" class="bot-v2-list-empty"><Layers3 :size="22" /><strong>Create a skill set</strong><span>Add a named set, then choose skill slots in rotation order.</span></div>
        <button v-for="(item, index) in items" :key="index" :aria-pressed="selected === index" :class="{ 'skill-set': skillKind(item) === 2 }" @click="selected = index">
          <Layers3 v-if="skillKind(item) === 2" :size="15" /><ShieldCheck v-else-if="skillKind(item) === 1" :size="15" /><Zap v-else :size="15" />
          <span><strong>{{ skillKind(item) === 2 ? skillSetName(item) || 'Unnamed set' : String(asRecord(item).Text || `Slot ${asRecord(item).Index ?? '?'}`) }}</strong><small>{{ skillSummary(item) }}</small></span>
          <small class="bot-v2-skill-number">{{ index + 1 }}</small>
        </button>
      </div>
      <div v-if="items.length" class="bot-v2-skill-properties" aria-label="Skill properties">
        <header><strong>{{ kind === 2 ? 'Skill set' : 'Skill' }} {{ selected + 1 }}</strong><div>
          <button aria-label="Move skill up" :disabled="disabled || selected === 0" @click="move(selected - 1)"><ArrowUp :size="14" /></button>
          <button aria-label="Move skill down" :disabled="disabled || selected === items.length - 1" @click="move(selected + 1)"><ArrowDown :size="14" /></button>
          <button aria-label="Duplicate skill" :disabled="disabled" @click="duplicate"><Copy :size="14" /></button>
          <button aria-label="Remove skill" :disabled="disabled" @click="remove"><Trash2 :size="14" /></button>
        </div></header>
        <label v-if="kind === 2"><span>Set name</span><input :value="skillSetName(entry)" :disabled="disabled" @input="patch({ Text: `[${change($event).toUpperCase()}]` })" /></label>
        <template v-else>
          <label><span>Display name</span><input :value="entry.Text ?? ''" :disabled="disabled" @input="patch({ Text: change($event) })" /></label>
          <div class="bot-v2-skill-pair">
            <label><span>Skill slot</span><select aria-label="Skill slot" :value="String(entry.Index ?? '')" :disabled="disabled" @change="patch({ Index: change($event) })"><option v-if="!slots.includes(String(entry.Index))" :value="String(entry.Index ?? '')">{{ entry.Index || 'Choose slot' }}</option><option v-for="slot in slots" :key="slot" :value="slot">{{ slot }}</option></select></label>
            <label><span>Skill type</span><select aria-label="Skill type" :value="kind" :disabled="disabled" @change="changeType(change($event))"><option :value="0">Normal</option><option :value="1">Safe</option><option v-if="kind !== 0 && kind !== 1" :value="kind">Existing type {{ kind }}</option></select></label>
          </div>
          <fieldset v-if="kind === 1" class="bot-v2-skill-condition"><legend>Use only when</legend>
            <div class="bot-v2-skill-pair"><label><span>Resource</span><select aria-label="Resource" :value="metric" :disabled="disabled" @change="patch({ SafeHp: change($event) === 'hp', SafeMp: change($event) === 'mp' })"><option value="hp">HP</option><option value="mp">MP</option><option v-if="metric === 'none'" value="none">No resource (existing)</option></select></label><label><span>Comparison</span><select aria-label="Comparison" :value="String(Boolean(entry.ComparisonType))" :disabled="disabled" @change="patch({ ComparisonType: change($event) === 'true' })"><option value="false">At or below ≤</option><option value="true">At or above ≥</option></select></label></div>
            <label><span>Threshold (%)</span><input type="number" min="0" max="100" :value="entry.SafePercentage ?? 0" :disabled="disabled" @input="patch({ SafePercentage: Number(change($event)) })" /></label>
            <p>{{ skillSummary(entry) }}</p>
          </fieldset>
        </template>
        <p class="bot-v2-skill-hint">{{ kind === 2 ? 'Use this set name in a Skill Set command.' : 'The bot uses this position in the selected set’s rotation.' }}</p>
      </div>
    </div>
  </div>
</template>
