import { botList, humanize } from './gbotPresentation';

export type BotRecord = Record<string, unknown>;
export interface EditorState { sessionId: string; name: string; revision: string; dirty: boolean; configuration: BotRecord }
export interface CommandTemplate { type: string; name: string; group: string }
export const asRecord = (value: unknown): BotRecord => value !== null && typeof value === 'object' && !Array.isArray(value) ? value as BotRecord : {};
export const commandType = (command: unknown) => { const parts = (String(asRecord(command).$type ?? 'Command').split(',')[0] ?? 'Command').split('.'); return parts[parts.length - 1] ?? 'Command'; };
export const commandName = (command: unknown) => humanize(commandType(command));
export const commandFields = (command: unknown) => Object.entries(asRecord(command)).filter(([key]) => !key.startsWith('$'));
export const listSections = ['Skills', 'Quests', 'Drops', 'Boosts', 'Items', 'NotifyUponDrop'];
export const flowPageSize = 60;

export function commandValues(command: unknown) {
  return commandFields(command).map(([key, value]) => {
    let text: string;
    if (value === null) text = 'None';
    else if (value === '') text = '(empty)';
    else if (typeof value === 'object') {
      const normalized = Array.isArray(value) || Array.isArray(asRecord(value).$values)
        ? botList(value) : Object.fromEntries(commandFields(value));
      text = JSON.stringify(normalized);
    } else text = String(value);
    return { key, value: text.length > 120 ? text.slice(0, 117) + '…' : text };
  });
}

export function skillKind(value: unknown): number {
  const type = asRecord(value).Type;
  return type === 'Label' ? 2 : type === 'Safe' ? 1 : type === 'Normal' ? 0 : Number(type ?? 0);
}
export function skillSetName(value: unknown): string {
  const text = String(asRecord(value).Text ?? '');
  return text.startsWith('[') && text.endsWith(']') ? text.slice(1, -1) : text;
}
export function createSkillEntry(index = '1', setName?: string): BotRecord {
  return { $type: 'Grimoire.Game.Data.Skill, Grimoire', Text: setName === undefined ? index : `[${setName.trim().toUpperCase()}]`,
    Type: setName === undefined ? 0 : 2, Index: setName === undefined ? index : '',
    SafePercentage: 50, SafeHp: false, SafeMp: false, ComparisonType: false };
}
export function skillSummary(value: unknown): string {
  const entry = asRecord(value);
  if (skillKind(value) === 2) return 'Skill set';
  const slot = `Slot ${String(entry.Index ?? '?')}`;
  if (skillKind(value) !== 1) return `${slot} · Normal`;
  const metric = entry.SafeHp ? 'HP' : entry.SafeMp ? 'MP' : 'Threshold';
  return `${slot} · ${metric} ${entry.ComparisonType ? '≥' : '≤'} ${String(entry.SafePercentage ?? 0)}%`;
}

// This is a view of the ordered legacy command list, never an execution engine.
// Positions are presentation state; moving a node never reorders GBot commands.
export function commandFlow(commands: unknown[], page: number, runningIndex = -1) {
  const start = page * flowPageSize;
  const visible = commands.slice(start, start + flowPageSize);
  const nodes = visible.map((command, offset) => {
    const index = start + offset;
    const fields = commandValues(command).slice(0, 2);
    return { id: String(index), type: 'command', position: { x: offset % 3 * 260, y: Math.floor(offset / 3) * 144 },
      data: { index, name: commandName(command), summary: fields.map(({ key, value }) => `${humanize(key)}: ${value}`).join(' · '), running: index === runningIndex } };
  });
  const edges = visible.slice(1).map((_, offset) => ({ id: `order-${start + offset}`, source: String(start + offset),
    target: String(start + offset + 1), type: 'smoothstep', label: 'next', class: 'command-order-edge', selectable: false }));
  return { nodes, edges };
}

export function editableFields(configuration: BotRecord) {
  return Object.keys(configuration).filter(key => !key.startsWith('$') && key !== 'Commands' && !listSections.includes(key));
}

export function sectionItems(configuration: BotRecord, key: string): unknown[] { return botList(configuration[key]); }

export function parseField(text: string, previous: unknown): unknown {
  if (typeof previous === 'string') return text;
  const value: unknown = JSON.parse(text);
  if (typeof previous === 'number' && (typeof value !== 'number' || !Number.isFinite(value))) throw new Error('Enter a valid number.');
  if (typeof previous === 'boolean' && typeof value !== 'boolean') throw new Error('Choose true or false.');
  return value;
}
