import fs from 'node:fs/promises';
import path from 'node:path';
import {readPrivate,writePrivate}from './private-files.mjs';

export function createFileActions({dialog,window,backend,data,generated}){
  let pickerOpen=false;
  return async function action(method,params={}){
    if(method==='plugins.project'&&params.example==='BotRunMonitor')return {name:'BotRunMonitor',source:await fs.readFile(path.join(generated,'examples/BotRunMonitor.cs'),'utf8')};
    if(pickerOpen)throw new Error('Another native file picker is open.');pickerOpen=true;
    try{
      if(method==='plugins.install'){
        const selection=await dialog.showOpenDialog(window(),{title:'Install a trusted native SDK plugin',properties:['openFile'],filters:[{name:'Portable SDK plugins',extensions:['dll']}]});
        if(selection.canceled||selection.filePaths.length!==1)return {cancelled:true};
        const selected=selection.filePaths[0];if(path.extname(selected).toLowerCase()!=='.dll')throw new Error('Choose a managed SDK plugin.');
        const bytes=await readPrivate(selected,4*1024*1024);
        const name=path.basename(selected,'.dll').replace(/[^A-Za-z0-9_-]/g,'_').replace(/^[^A-Za-z]*/,'').slice(0,64)||'ImportedPlugin';
        await backend.request('plugins.installBinary',{name,bytes:bytes.toString('base64')});return {cancelled:false};
      }
      if(method==='bots.importSet'){
        const selection=await dialog.showOpenDialog(window(),{title:'Import an equipment set into native storage',properties:['openFile'],filters:[{name:'Grimoire equipment sets',extensions:['gset']}]});
        if(selection.canceled||selection.filePaths.length!==1)return {cancelled:true};
        const selected=selection.filePaths[0];if(path.extname(selected).toLowerCase()!=='.gset')throw new Error('Invalid equipment set.');
        const text=(await readPrivate(selected,8*1024*1024)).toString('utf8');await backend.request('sets.import',{name:path.basename(selected),text});return {cancelled:false};
      }
      if(method==='bots.import'||method==='plugins.import'){
        const bot=method==='bots.import',extension=bot?'gbot':'cs';
        const selection=await dialog.showOpenDialog(window(),{title:bot?'Import GBot':'Import SDK plugin source',properties:['openFile'],filters:[{name:bot?'Grimoire bots':'C# plugin source',extensions:[extension]}]});
        if(selection.canceled||selection.filePaths.length!==1)return {cancelled:true};
        const selected=selection.filePaths[0];if(path.extname(selected).toLowerCase()!=='.'+extension)throw new Error('Invalid source file.');
        const source=(await readPrivate(selected,bot?8*1024*1024:256*1024)).toString('utf8');
        if(!bot)return {cancelled:false,name:path.basename(selected,'.cs').replace(/[^A-Za-z0-9_-]/g,'_').replace(/^[^A-Za-z]*/,'')||'ImportedPlugin',source};
        const result=await backend.request('bots.load',{text:source,name:path.basename(selected)});
        await writePrivate(path.join(data,'Bots',path.basename(selected)),source);
        return {cancelled:false,state:result};
      }
      let bytes,extension,name;
      if(method==='bots.export'){bytes=(await backend.request('bots.document')).text;extension='gbot';name='NativeBot.gbot';}
      else if(method==='plugins.export'){const result=await backend.request('plugins.export',params);bytes=Buffer.from(result.bytes,'base64');extension='dll';name='NativePlugin.dll';}
      else if(method==='plugins.exportSdk'){bytes=await fs.readFile(path.join(generated,'backend/Grimoire.PluginSdk.dll').replace(/app\.asar([/\\])/,'app.asar.unpacked$1'));extension='dll';name='Grimoire.PluginSdk.dll';}
      else throw new Error('Unknown file action.');
      const selection=await dialog.showSaveDialog(window(),{defaultPath:name,filters:[{name:extension.toUpperCase(),extensions:[extension]}]});
      if(selection.canceled||!selection.filePath)return {cancelled:true};
      if(path.extname(selection.filePath).toLowerCase()!=='.'+extension)throw new Error('Invalid export filename.');
      await writePrivate(selection.filePath,bytes,{ownedDirectory:false});return {cancelled:false};
    }finally{pickerOpen=false;}
  };
}
