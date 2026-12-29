export interface CommandPresentation {index:number;name:string;group:string;fields:{name:string;value:string}[]}
const record=(value:unknown):Record<string,unknown>=>value!==null&&typeof value==='object'&&!Array.isArray(value)?value as Record<string,unknown>:{};
export function botList(value:unknown):unknown[]{return Array.isArray(value)?value:Array.isArray(record(value).$values)?record(value).$values as unknown[]:[];}
export const humanize=(value:string)=>value.replace(/^Cmd/,'').replace(/([a-z0-9])([A-Z])/g,'$1 $2').replace(/_/g,' ');
function text(value:unknown,depth=0):string{
  if(value===null)return 'None';
  if(typeof value==='boolean')return value?'Enabled':'Disabled';
  if(typeof value==='string'||typeof value==='number')return String(value).slice(0,1000);
  if(depth>=2)return 'Nested settings';
  const list=botList(value);if(Array.isArray(value)||Array.isArray(record(value).$values))return list.slice(0,8).map(v=>text(v,depth+1)).join(', ')+(list.length>8?'…':'');
  return Object.entries(record(value)).filter(([key])=>!key.startsWith('$')).slice(0,6).map(([key,item])=>`${humanize(key)}: ${text(item,depth+1)}`).join(' · ')||'Default';
}
export function presentGbot(content:string){
  if(content.length>4*1024*1024||new TextEncoder().encode(content).byteLength>4*1024*1024)throw new Error('Preview exceeds the GBot size limit.');
  const configuration=record(JSON.parse(content));
  const raw=botList(configuration.Commands);
  if(!raw.length||raw.length>10000)throw new Error('No supported command sequence was found.');
  const commands:CommandPresentation[]=raw.map((value,index)=>{
    const command=record(value),type=typeof command.$type==='string'?command.$type.split(',')[0]??'Command':'Command';
    const segments=type.split('.');
    return {index:index+1,name:humanize(segments[segments.length-1]??'Command'),group:segments.length>2?segments[segments.length-2]??'General':'General',
      fields:Object.entries(command).filter(([key])=>!key.startsWith('$')).slice(0,12).map(([name,value])=>({name:humanize(name),value:text(value)}))};
  });
  const settings=Object.entries(configuration).filter(([key,value])=>!key.startsWith('$')&&!['Commands','Author','Description','Skills','Quests','Drops','Boosts'].includes(key)&&['string','number','boolean'].includes(typeof value)).slice(0,40).map(([name,value])=>({name:humanize(name),value:text(value)}));
  return {commands,settings,skills:botList(configuration.Skills).map(value=>text(value)),quests:botList(configuration.Quests).map(value=>text(value)),drops:botList(configuration.Drops).map(value=>text(value)),description:typeof configuration.Description==='string'?configuration.Description.slice(0,4000):'',author:typeof configuration.Author==='string'?configuration.Author.slice(0,128):''};
}
