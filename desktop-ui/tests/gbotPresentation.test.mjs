import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import ts from 'typescript';
const compiled=ts.transpileModule(readFileSync(new URL('../src/gbotPresentation.ts',import.meta.url),'utf8'),{compilerOptions:{target:ts.ScriptTarget.ES2020,module:ts.ModuleKind.ESNext}}).outputText;
const {presentGbot}=await import('data:text/javascript;base64,'+Buffer.from(compiled).toString('base64'));
test('legacy wrapped lists produce ordered command cards and settings',()=>{
 const bot=presentGbot(JSON.stringify({Commands:{$values:[{$type:'Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire',Delay:321},{$type:'Grimoire.Botting.Commands.Combat.CmdAttack, Grimoire',Monster:'*'}]},Skills:{$values:[{Index:1}]},Drops:['Synthetic drop'],BotDelay:1000,EnablePickup:true}));
 assert.equal(bot.commands[0].name,'Delay');assert.equal(bot.commands[0].fields[0].value,'321');assert.equal(bot.commands[1].index,2);assert.equal(bot.commands[1].group,'Combat');assert.equal(bot.skills.length,1);assert.equal(bot.drops.length,1);assert.equal(bot.settings.find(v=>v.name==='Enable Pickup').value,'Enabled');
});
test('preview treats markup as text and bounds fields and large sequences',()=>{
 const bot=presentGbot(JSON.stringify({Commands:[{$type:'CmdDelay',Text:'<img src=x onerror=bad()>',Nested:{a:{b:{c:'bounded'}}}}]}));
 assert.equal(bot.commands[0].fields[0].value,'<img src=x onerror=bad()>');
 assert.throws(()=>presentGbot('{'));assert.throws(()=>presentGbot('{"Commands":[]}'));assert.throws(()=>presentGbot(' '.repeat(4*1024*1024+1)));
});

test('GBot previews accept 2 MiB and enforce a 4 MiB UTF-8 bound',()=>{
 const value={Commands:[{$type:'CmdDelay',Delay:1}],Description:''};
 const overhead=Buffer.byteLength(JSON.stringify(value));
 const content=(length)=>JSON.stringify({...value,Description:'x'.repeat(length-overhead)});
 assert.equal(presentGbot(content(2*1024*1024)).commands.length,1);
 assert.equal(presentGbot(content(4*1024*1024)).commands.length,1);
 assert.throws(()=>presentGbot(content(4*1024*1024+1)));
 assert.throws(()=>presentGbot(JSON.stringify({...value,Description:'界'.repeat(1500000)})));
});
