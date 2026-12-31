<script setup lang="ts">
import { computed, nextTick, ref } from "vue";
import { ArrowLeft, ArrowRight, ArrowUpRight, ChevronDown, CircleHelp, GitBranch, ListTree, MessageSquare, Search, Send, X } from "@lucide/vue";
import { faqEntries, searchFaq, type FaqEntry } from "../faqContent";

const emit = defineEmits<{ link: [url: string]; report: [] }>();
const query = ref(""), open = ref(false), activeIndex = ref(-1);
const selected = ref<FaqEntry>();
const viewAll = ref(false);
const input = ref<HTMLInputElement>(), answerHeading = ref<HTMLElement>();
const matches = computed(() => searchFaq(query.value));
const suggestions = computed(() => matches.value.slice(0, 8));
const browseEntries = computed(() => query.value.trim() ? matches.value : faqEntries);
const popup = computed(() => !viewAll.value && open.value && Boolean(query.value.trim()) && !selected.value);
const expanded = computed(() => popup.value && suggestions.value.length > 0);
const activeOption = computed(() => expanded.value && activeIndex.value >= 0 ? `faq-option-${suggestions.value[activeIndex.value]?.id}` : undefined);

function edit(event: Event) {
  query.value = (event.target as HTMLInputElement).value;
  selected.value = undefined; activeIndex.value = -1; open.value = true;
}
async function choose(entry: FaqEntry) {
  selected.value = entry; query.value = entry.question; closePopup();
  await nextTick();
  answerHeading.value?.focus({ preventScroll: true });
  answerHeading.value?.scrollIntoView({ block: "nearest" });
}
async function clear() {
  query.value = ""; selected.value = undefined; closePopup();
  await nextTick(); input.value?.focus();
}
async function toggleView() {
  viewAll.value = !viewAll.value;
  await clear();
}
function closePopup() { open.value = false; activeIndex.value = -1; }
function blur(event: FocusEvent) {
  if (!(event.relatedTarget instanceof Node) || !(event.currentTarget as HTMLElement).contains(event.relatedTarget)) closePopup();
}
function keyboard(event: KeyboardEvent) {
  if (event.isComposing || viewAll.value) return;
  if (event.key === "Escape" && popup.value) { event.preventDefault(); event.stopPropagation(); closePopup(); return; }
  if (!["ArrowDown", "ArrowUp", "Enter"].includes(event.key) || !query.value.trim() || selected.value) return;
  if (event.key === "Enter") {
    if (expanded.value && suggestions.value.length) { event.preventDefault(); void choose(suggestions.value[Math.max(0, activeIndex.value)]!); }
    return;
  }
  if (!suggestions.value.length) return;
  event.preventDefault(); open.value = true;
  activeIndex.value = event.key === "ArrowDown" ? (activeIndex.value + 1) % suggestions.value.length
    : (activeIndex.value <= 0 ? suggestions.value.length : activeIndex.value) - 1;
  void nextTick(() => document.getElementById(activeOption.value ?? "")?.scrollIntoView({ block: "nearest" }));
}
</script>

<template>
  <section class="home-faq home-feed" :class="{ 'has-answer': selected, searching: popup, 'view-all': viewAll }" aria-label="Frequently asked questions">
    <div class="faq-view-toolbar">
      <button type="button" :aria-pressed="viewAll" :aria-controls="viewAll ? 'faq-all-questions' : undefined" @click="toggleView">
        <ArrowLeft v-if="viewAll" :size="14" aria-hidden="true" /><ListTree v-else :size="14" aria-hidden="true" />
        {{ viewAll ? 'Back to search' : 'View all questions' }}
      </button>
    </div>
    <div class="faq-main">
      <div class="faq-search-home">
        <span class="faq-mark" aria-hidden="true"><CircleHelp :size="24" /></span>
        <header><span class="eyebrow">Grimoire help</span><h1>{{ viewAll ? 'All questions' : 'How can we help?' }}</h1><p>{{ viewAll ? 'Browse every question or search to filter the list.' : 'Search guides, tutorials, and answers about Grimoire.' }}</p></header>
        <div class="faq-search-area" @focusout="blur">
          <div class="faq-search"><Search :size="18" aria-hidden="true" />
            <input ref="input" :value="query" type="search" :role="viewAll ? 'searchbox' : 'combobox'" aria-label="Search frequently asked questions"
              :aria-autocomplete="viewAll ? 'none' : 'list'" :aria-haspopup="viewAll ? undefined : 'listbox'" :aria-expanded="viewAll ? undefined : expanded"
              :aria-controls="expanded ? 'faq-suggestions' : undefined" :aria-activedescendant="activeOption"
              aria-describedby="faq-search-hint" placeholder="Ask about bots, accounts, performance…" maxlength="160"
              autocomplete="off" spellcheck="false" @input="edit" @keydown="keyboard" @focus="open = true" />
            <button v-if="query" type="button" aria-label="Clear FAQ search" @click="clear"><X :size="16" /></button>
          </div>
          <div v-if="popup" class="faq-autocomplete">
            <template v-if="suggestions.length">
              <p class="faq-match-count">{{ matches.length }} matching {{ matches.length === 1 ? 'question' : 'questions' }}<span v-if="matches.length > suggestions.length"> · showing {{ suggestions.length }}</span></p>
              <ul id="faq-suggestions" role="listbox" aria-label="Matching FAQ questions">
                <li v-for="(entry, index) in suggestions" :id="`faq-option-${entry.id}`" :key="entry.id" role="option"
                  :aria-selected="activeIndex === index" @pointerdown.prevent @click="choose(entry)" @pointermove="activeIndex = index">
                  <span><strong>{{ entry.question }}</strong><small>{{ entry.category }}</small></span><ArrowRight :size="15" aria-hidden="true" />
                </li>
              </ul>
              <p class="faq-list-hint">↑ ↓ to explore · Enter to open · Esc to dismiss</p>
            </template>
            <p v-else class="faq-empty" role="status">No matching questions. Try another phrase, or contact us below.</p>
          </div>
        </div>
        <p id="faq-search-hint" class="faq-search-hint">{{ viewAll ? 'Search filters questions, answers, keywords, and tutorial steps.' : selected ? 'Search again to explore another topic.' : 'Type a topic, then choose a question to see its answer.' }}</p>
      </div>
      <section v-if="viewAll" id="faq-all-questions" class="faq-browser" aria-label="All FAQ questions">
        <div class="faq-browser-heading"><h2>Questions</h2><span role="status">{{ query.trim() ? `${browseEntries.length} of ${faqEntries.length} questions` : `${faqEntries.length} questions` }}</span></div>
        <details v-for="entry in browseEntries" :key="entry.id" class="faq-browse-item">
          <summary><span><strong>{{ entry.question }}</strong><small>{{ entry.category }}</small></span><ChevronDown :size="15" aria-hidden="true" /></summary>
          <div class="faq-browse-answer"><p>{{ entry.answer }}</p><ol v-if="entry.steps"><li v-for="step in entry.steps" :key="step">{{ step }}</li></ol></div>
        </details>
        <p v-if="!browseEntries.length" class="faq-empty">No matching questions. Try another phrase or clear the search to see all questions.</p>
      </section>
      <article v-if="selected" class="faq-answer" aria-labelledby="faq-answer-heading">
        <header><span>{{ selected.category }}</span><button type="button" aria-label="Close FAQ answer" @click="clear"><X :size="15" /></button></header>
        <h2 id="faq-answer-heading" ref="answerHeading" tabindex="-1">{{ selected.question }}</h2>
        <p>{{ selected.answer }}</p>
        <ol v-if="selected.steps"><li v-for="step in selected.steps" :key="step">{{ step }}</li></ol>
      </article>
    </div>
    <footer class="faq-contact"><div><h2>Still need help?</h2><p>Ask a question or send an issue report. Remove private information before sharing.</p></div><div>
      <button type="button" @click="emit('link', 'https://www.reddit.com/user/Helpful_Cow466/')"><MessageSquare :size="14" />Contact on Reddit<ArrowUpRight :size="12" /></button>
      <button type="button" @click="emit('link', 'https://github.com/UnknownSecurity/grimoire-exodus/issues/new')"><GitBranch :size="14" />GitHub issue<ArrowUpRight :size="12" /></button>
      <button type="button" @click="emit('report')"><Send :size="14" />Report issue form</button>
    </div></footer>
  </section>
</template>

<style scoped>
.home-faq { display: flex; flex-direction: column; min-height: 100%; padding: 20px; color: var(--text); border: 1px solid var(--border); border-radius: 12px; background: radial-gradient(ellipse at 50% 20%, #8540bf0c, transparent 65%), var(--surface-1); }
.faq-view-toolbar { display: flex; justify-content: flex-end; padding-bottom: 8px; }
.faq-view-toolbar button { display: inline-flex; align-items: center; gap: 7px; min-height: 30px; padding: 6px 10px; color: #d3b1ee; border: 1px solid #8652ae55; border-radius: 7px; background: var(--surface-2); font: inherit; font-size: 11px; cursor: pointer; }
.faq-view-toolbar button:hover { border-color: #aa70d4; background: var(--surface-3); }
.faq-main { display: flex; flex: 1 0 auto; flex-direction: column; align-items: center; justify-content: center; min-height: 310px; padding: 32px 0; }
.faq-search-home { width: min(620px, 100%); text-align: center; }
.faq-mark { display: inline-grid; place-items: center; width: 44px; height: 44px; margin-bottom: 14px; color: #c594ed; border: 1px solid #8652ae45; border-radius: 13px; background: #824bb314; }
header h1 { margin: 8px 0; font-size: 27px; letter-spacing: -.035em; }
.faq-search-home header > p { margin: 0 0 23px; color: var(--muted); font-size: 12px; line-height: 1.6; }
.faq-search-area { position: relative; width: 100%; text-align: left; }
.faq-search { display: flex; align-items: center; gap: 10px; min-height: 46px; padding: 0 12px; color: #b8a3ce; border: 1px solid #74508f88; border-radius: 10px; background: var(--surface-2); box-shadow: 0 8px 28px #0002; }
.faq-search:focus-within { border-color: #ba7fed; box-shadow: 0 0 0 3px #a45cdb14; }
.faq-search > svg { flex-shrink: 0; }
.faq-search input { min-width: 0; width: 100%; height: 44px; padding: 0; color: var(--text); border: 0; outline: 0; background: transparent; font: inherit; font-size: 13px; }
.faq-search input::-webkit-search-cancel-button { display: none; }
.faq-search button, .faq-answer header button { display: grid; place-items: center; flex-shrink: 0; width: 28px; height: 28px; padding: 0; color: var(--muted); border: 0; border-radius: 5px; background: transparent; cursor: pointer; }
.faq-search button:hover, .faq-answer header button:hover { color: var(--text); background: var(--surface-3); }
.faq-search-hint { margin: 12px 0 0; color: var(--muted); font-size: 10px; line-height: 1.5; }
.faq-autocomplete { position: absolute; z-index: 22; top: calc(100% + 7px); left: 0; width: 100%; overflow: hidden; border: 1px solid #795394aa; border-radius: 10px; background: var(--surface-2); box-shadow: 0 14px 36px #0007; }
.faq-match-count, .faq-list-hint { margin: 0; padding: 8px 12px; color: var(--muted); font-size: 10px; }
.faq-match-count { border-bottom: 1px solid var(--border); }
.faq-autocomplete ul { max-height: min(260px, 34vh); overflow: auto; margin: 0; padding: 4px; list-style: none; }
.faq-autocomplete li { display: flex; align-items: center; justify-content: space-between; gap: 14px; padding: 10px; border-radius: 6px; cursor: pointer; }
.faq-autocomplete li[aria-selected=true] { background: #a364d725; }
.faq-autocomplete li > span { display: grid; gap: 4px; }
.faq-autocomplete strong { font-size: 12px; font-weight: 500; line-height: 1.5; }
.faq-autocomplete small { color: var(--muted); font-size: 10px; }
.faq-autocomplete li > svg { flex-shrink: 0; color: #b78add; }
.faq-list-hint { border-top: 1px solid var(--border); }
.faq-empty { margin: 0; padding: 15px; color: var(--muted); font-size: 12px; line-height: 1.6; }
.has-answer .faq-main, .searching .faq-main { justify-content: flex-start; padding-top: 8px; padding-bottom: 24px; }
.view-all .faq-main { justify-content: flex-start; min-height: 0; padding-top: 8px; padding-bottom: 24px; }
.view-all .faq-search-home { width: 100%; padding-bottom: 0; text-align: left; }
.view-all .faq-search-home .eyebrow { display: none; }
.view-all .faq-search-home header h1 { margin: 0 0 4px; font-size: 20px; }
.view-all .faq-search-home header > p { margin-bottom: 14px; }
.has-answer .faq-mark, .searching .faq-mark, .view-all .faq-mark { display: none; }
.has-answer header h1, .searching header h1, .view-all header h1 { font-size: 23px; }
.faq-browser { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); align-items: start; gap: 12px; width: 100%; margin-top: 20px; }
.faq-browser-heading { grid-column: 1 / -1; display: flex; align-items: center; justify-content: space-between; gap: 12px; }
.faq-browser-heading h2 { margin: 0; font-size: 14px; }
.faq-browser-heading > span { color: var(--muted); font-size: 11px; }
.faq-browse-item { min-width: 0; overflow: hidden; border: 1px solid var(--border); border-radius: 8px; background: var(--surface-2); }
.faq-browser > .faq-empty { grid-column: 1 / -1; }
.faq-browse-item summary { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 13px 14px; list-style: none; cursor: pointer; }
.faq-browse-item summary::-webkit-details-marker { display: none; }
.faq-browse-item summary > span { display: grid; gap: 5px; }
.faq-browse-item summary strong { font-size: 12px; font-weight: 500; line-height: 1.5; }
.faq-browse-item summary small { color: var(--muted); font-size: 10px; }
.faq-browse-item summary > svg { flex-shrink: 0; color: #b78add; }
.faq-browse-item[open] summary > svg { transform: rotate(180deg); }
.faq-browse-item summary:focus-visible { outline: 2px solid var(--accent-strong); outline-offset: -2px; }
.faq-browse-answer { padding: 0 14px 14px; color: #c6c1cf; font-size: 12px; line-height: 1.8; }
.faq-browse-answer p { margin: 0; }
.faq-browse-answer ol { padding-left: 20px; margin: 10px 0 0; }
.faq-browse-answer li + li { margin-top: 7px; }
.faq-answer { width: min(720px, 100%); margin-top: 25px; padding: 20px; border: 1px solid var(--border); border-radius: 10px; background: var(--surface-2); }
.faq-answer header { display: flex; align-items: center; justify-content: space-between; gap: 12px; color: #bb95d8; font-size: 10px; }
.faq-answer h2 { margin: 8px 0 12px; outline: none; font-size: 18px; line-height: 1.5; }
.faq-answer > p, .faq-answer ol { color: #c6c1cf; font-size: 12px; line-height: 1.8; }
.faq-answer > p { margin: 0; }
.faq-answer ol { padding-left: 20px; margin: 12px 0 0; }
.faq-answer li + li { margin-top: 7px; }
.faq-contact { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 12px; flex-shrink: 0; margin-top: auto; padding: 14px 16px; border: 1px solid #8652ae40; border-radius: 10px; background: #743aa909; }
.faq-contact h2 { margin: 0 0 5px; font-size: 13px; }
.faq-contact p { max-width: 390px; margin: 0; color: var(--muted); font-size: 11px; line-height: 1.6; }
.faq-contact > div:last-child { display: flex; flex-wrap: wrap; gap: 7px; }
.faq-contact button { display: inline-flex; align-items: center; gap: 6px; padding: 7px 9px; color: #d3b1ee; border: 1px solid var(--border); border-radius: 6px; background: var(--surface-2); font: inherit; font-size: 11px; cursor: pointer; }
.faq-contact button:hover { border-color: #8652ae; }
@media (max-width: 1000px) { .home-faq { padding: 14px; } .faq-contact { padding: 12px; } }
@media (max-width: 800px) { .faq-browser { grid-template-columns: minmax(0, 1fr); } }
@media (max-height: 650px) { .faq-main { min-height: 270px; padding: 26px 0; } .faq-mark { margin-bottom: 8px; } }
</style>
