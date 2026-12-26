import fs from 'node:fs/promises';
import path from 'node:path';
import {fileURLToPath}from 'node:url';
import {spawnSync}from 'node:child_process';
const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'../..');
const output=path.join(root,'linux-native/generated/backend-contracts');
await fs.mkdir(output,{recursive:true});
const project=await fs.readFile(path.join(root,'app/Grimoire.csproj'),'utf8');
const members=[...project.matchAll(/<Compile Include="([^"]+)"/g)].map(match=>match[1].replaceAll('\\','/'));
const namespaces=new Map();
for(const member of members.filter(name=>/^Grimoire\.(Botting\.Commands|Game\.Data)/.test(name))){
  const source=(await fs.readFile(path.join(root,'app',member),'utf8')).replace(/\/\*[\s\S]*?\*\/|\/\/[^\r\n]*/g,'');
  const space=/namespace\s+(Grimoire[\w.]*)/.exec(source)?.[1];
  if(!space)continue;
  for(const match of source.matchAll(/public\s+(?:(?:sealed|abstract|static|partial)\s+)*class\s+(\w+)/g)){
    const key=`${space}.${match[1]}`;
    if(key==='Grimoire.Game.Data.Faction')continue; // Pure model is linked unchanged, including reputation arithmetic.
    if(namespaces.has(key))throw new Error('Duplicate native bot contract.');
    namespaces.set(key,{space,name:match[1],command:match[1].startsWith('Cmd')});
  }
}
// Data-only generated types preserve legacy names and every serialized field.
// They never execute source code: the native engine preflights its explicit
// executor registry before a run. Unknown/malicious metadata still passes through
// the original BotJson allowlist, including metadata inside extension fields.
await fs.writeFile(path.join(output,'Contracts.cs'),[...namespaces.values()].map(({space,name,command})=>`namespace ${space} { public class ${name} : Grimoire.Native.${command?'NativeCommand':'NativeRecord'} {} }`).join('\n'));
let configuration=await fs.readFile(path.join(root,'app/Grimoire.Botting/Configuration.cs'),'utf8');
if(!configuration.includes('public Configuration()'))throw new Error('Review native configuration preservation after a model change.');
configuration=configuration.replace('public Configuration()', '[Newtonsoft.Json.JsonExtensionData]\n public System.Collections.Generic.IDictionary<string, Newtonsoft.Json.Linq.JToken> NativeExtensionData { get; set; }\n public Configuration()');
configuration=configuration.replace('public Configuration()',`public Configuration NativeCopy() { var copy=(Configuration)MemberwiseClone(); copy.Skills=new List<Skill>(Skills); copy.Quests=new List<Quest>(Quests); copy.Boosts=new List<InventoryItem>(Boosts); copy.Drops=new List<string>(Drops); copy.Items=new List<string>(Items); copy.NotifyUponDrop=new List<string>(NotifyUponDrop); return copy; }\n public Configuration()`);
await fs.writeFile(path.join(output,'Configuration.cs'),configuration);
let serializer=await fs.readFile(path.join(root,'app/Grimoire.Botting/BotJson.cs'),'utf8');
const anchor='assemblyName = serializedType.Assembly.GetName().Name;\n                typeName = serializedType.FullName;';
const normalized=serializer.replaceAll('\r\n','\n');
if(!normalized.includes(anchor))throw new Error('Review native legacy assembly aliases after BotJson changes.');
serializer=normalized.replace(anchor,`assemblyName = serializedType.Assembly == CoreAssembly ? "mscorlib" : serializedType.Assembly.GetName().Name;
                typeName = serializedType.FullName.Replace(CoreAssembly.FullName, "mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");`);
await fs.writeFile(path.join(output,'BotJson.cs'),serializer);
const executable=process.env.GRIMOIRE_DOTNET||'dotnet';
const action=process.argv.includes('--test')?'test':'publish';
const locked=await fs.access(path.join(root,'linux-native/backend/packages.lock.json')).then(()=>['-p:RestoreLockedMode=true'],()=>[]);
const args=action==='test'?['run','--project',path.join(root,'linux-native/backend/Grimoire.Native.csproj'),...locked,'--','--self-test',root]:
  ['publish',path.join(root,'linux-native/backend/Grimoire.Native.csproj'),...locked,'-c','Release','-r','linux-x64','--self-contained','true','-o',path.join(root,'linux-native/generated/backend')];
const result=spawnSync(executable,args,{stdio:'inherit',env:{...process.env,DOTNET_CLI_TELEMETRY_OPTOUT:'1',DOTNET_NOLOGO:'1'}});
if(result.status!==0)process.exit(result.status||1);
if(action==='publish'){
  const licenses=path.join(root,'linux-native/generated/licenses');await fs.mkdir(licenses,{recursive:true});
  const candidates=executable.includes(path.sep)?[executable]:(process.env.PATH||'').split(path.delimiter).map(directory=>path.join(directory,executable));
  let dotnetRoot;
  for(const candidate of candidates){try{dotnetRoot=path.dirname(await fs.realpath(candidate));break;}catch{}}
  if(!dotnetRoot)throw new Error('Cannot locate native runtime license files.');
  for(const name of ['LICENSE.txt','ThirdPartyNotices.txt'])await fs.copyFile(path.join(dotnetRoot,name),path.join(licenses,'dotnet-'+name));
  const cacheResult=spawnSync(executable,['nuget','locals','global-packages','--list'],{encoding:'utf8'});
  const cache=/global-packages:\s*(.+)/.exec(cacheResult.stdout)?.[1]?.trim();if(!cache)throw new Error('Cannot locate dependency license files.');
  await fs.copyFile(path.join(cache,'newtonsoft.json/13.0.3/LICENSE.md'),path.join(licenses,'Newtonsoft.Json-LICENSE.md'));
  await fs.copyFile(path.join(cache,'microsoft.codeanalysis.common/4.14.0/ThirdPartyNotices.rtf'),path.join(licenses,'Roslyn-ThirdPartyNotices.rtf'));
}
