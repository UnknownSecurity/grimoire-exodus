import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import ts from 'typescript';
const compile = file => ts.transpileModule(readFileSync(new URL(file, import.meta.url), 'utf8'), { compilerOptions: { target: ts.ScriptTarget.ES2020, module: ts.ModuleKind.ESNext } }).outputText;
const presentation = 'data:text/javascript;base64,' + Buffer.from(compile('../src/gbotPresentation.ts')).toString('base64');
const module = compile('../src/botManagerV2.ts').replace("'./gbotPresentation'", JSON.stringify(presentation));
const { commandFlow, commandName, commandValues, createSkillEntry, skillKind, skillSetName, skillSummary, parseField, sectionItems } = await import('data:text/javascript;base64,' + Buffer.from(module).toString('base64'));

test('flow pages preserve legacy ordering and payloads without generating execution logic', () => {
  const commands = Array.from({ length: 125 }, (_, index) => ({ $type: 'Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire', Delay: index }));
  const original = JSON.stringify(commands);
  const flow = commandFlow(commands, 1, 62);
  assert.equal(flow.nodes.length, 60);
  assert.equal(flow.nodes[0].id, '60'); assert.equal(flow.nodes[59].id, '119');
  assert.deepEqual(flow.edges.map(edge => [edge.source, edge.target]), Array.from({ length: 59 }, (_, index) => [String(index + 60), String(index + 61)]));
  assert.equal(flow.nodes[2].data.running, true);
  flow.nodes[0].position.x = 1000;
  assert.equal(JSON.stringify(commands), original);
  assert.equal(commandFlow(commands, 2).nodes.length, 5);
  assert.equal(commandName(commands[0]), 'Delay');
});

test('editor preserves wrapped lists and primitive field types', () => {
  assert.deepEqual(sectionItems({ Drops: { $type: 'List', $values: ['Synthetic'] } }, 'Drops'), ['Synthetic']);
  assert.deepEqual(sectionItems({ Drops: [] }, 'Drops'), []);
  assert.equal(parseField('123', ''), '123');
  assert.equal(parseField('123', 0), 123);
  assert.equal(parseField('false', true), false);
  assert.deepEqual(parseField('{"$type":"Legacy","Value":1}', {}), { $type: 'Legacy', Value: 1 });
  assert.throws(() => parseField('"123"', 0)); assert.throws(() => parseField('1', true));
});

test('command value summaries retain zero, false, nested values and escape markup through text rendering', () => {
  const command = { $type: 'Legacy', Delay: 0, Enabled: false, Empty: '', Missing: null, List: { $values: ['One', 'Two'] }, Item: { $type: 'LegacyItem', Name: '<synthetic>' } };
  const original = JSON.stringify(command);
  assert.deepEqual(commandValues(command), [
    { key: 'Delay', value: '0' }, { key: 'Enabled', value: 'false' }, { key: 'Empty', value: '(empty)' },
    { key: 'Missing', value: 'None' }, { key: 'List', value: '["One","Two"]' }, { key: 'Item', value: '{"Name":"<synthetic>"}' }
  ]);
  assert.equal(JSON.stringify(command), original);
  assert.equal(commandValues({ Text: 'x'.repeat(300) })[0].value.length, 118);
});

test('skill controls use the legacy bracketed labels and existing safe-skill flags', () => {
  const label = createSkillEntry('', 'Farming');
  assert.equal(label.$type, 'Grimoire.Game.Data.Skill, Grimoire');
  assert.equal(label.Text, '[FARMING]'); assert.equal(skillKind(label), 2); assert.equal(skillSetName(label), 'FARMING');
  const normal = createSkillEntry('3');
  assert.equal(normal.Index, '3'); assert.equal(normal.Type, 0); assert.equal(skillSummary(normal), 'Slot 3 · Normal');
  assert.equal(skillSummary({ ...normal, Type: 1, SafeMp: true, SafePercentage: 40 }), 'Slot 3 · MP ≤ 40%');
  assert.equal(skillSummary({ ...normal, Type: 1, SafeHp: true, SafeMp: true, ComparisonType: true, SafePercentage: 80 }), 'Slot 3 · HP ≥ 80%');
  assert.equal(skillKind({ Type: 'Safe' }), 1);
});
