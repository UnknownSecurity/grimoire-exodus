import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import ts from 'typescript';
const compiled=ts.transpileModule(readFileSync(new URL('../src/faqContent.ts',import.meta.url),'utf8'),
  {compilerOptions:{target:ts.ScriptTarget.ES2020,module:ts.ModuleKind.ESNext}}).outputText;
const {faqEntries,searchFaq}=await import('data:text/javascript;base64,'+Buffer.from(compiled).toString('base64'));

test('FAQ catalogue has unique questions, useful content, and no release-specific version numbers',()=>{
  assert.equal(new Set(faqEntries.map(entry=>entry.id)).size,faqEntries.length);
  assert.equal(new Set(faqEntries.map(entry=>entry.question)).size,faqEntries.length);
  for(const entry of faqEntries){
    assert.ok(entry.question.endsWith('?')&&entry.category&&entry.answer.length>60);
    assert.doesNotMatch([entry.question,entry.answer,...entry.steps??[]].join(' '),/\bv?\d+\.\d+\.\d+\b/i);
  }
});
test('blank and punctuation-only searches never reveal the catalogue',()=>{
  for(const query of ['', '   ', '???', '—'])assert.deepEqual(searchFaq(query),[]);
});
test('FAQ autocomplete finds partial words, aliases, and tutorial steps',()=>{
  assert.equal(searchFaq('reclai mem')[0].id,'memory');
  assert.equal(searchFaq('RAM')[0].id,'memory');
  assert.ok(searchFaq('keybind').some(entry=>entry.id==='hotkeys'));
  assert.ok(searchFaq('quickload').some(entry=>entry.id==='load-bot'));
  assert.ok(searchFaq('Review quests').some(entry=>entry.id==='load-bot'));
  assert.ok(searchFaq('AUTO-RELOGIN').some(entry=>entry.id==='disconnect'));
  assert.equal(searchFaq('C#')[0].id,'plugins');
});
test('question matches rank ahead of answer-only matches, without rearranging the source',()=>{
  const entries=[{id:'body',category:'Guide',question:'Something else?',answer:'Memory advice'},
    {id:'question',category:'Guide',question:'Memory?',answer:'Useful advice'}];
  assert.deepEqual(searchFaq('memory',entries).map(entry=>entry.id),['question','body']);
  assert.deepEqual(entries.map(entry=>entry.id),['body','question']);
});
test('FAQ search requires all terms, treats markup as text, and returns only known entries',()=>{
  assert.deepEqual(searchFaq('nonexistent-phrase-synthetic'),[]);
  assert.deepEqual(searchFaq('<script>alert(synthetic)</script>'),[]);
  const known=new Set(faqEntries);
  for(const query of ['bot','support','memory','server','plugin','account'])
    assert.ok(searchFaq(query).every(entry=>known.has(entry)));
  assert.deepEqual(searchFaq('récláim MEMORY'),searchFaq('reclaim memory'));
});
