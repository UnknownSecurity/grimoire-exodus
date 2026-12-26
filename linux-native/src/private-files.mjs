import fs from 'node:fs/promises';
import path from 'node:path';
import {randomUUID}from 'node:crypto';

export async function writePrivate(file,bytes,{ownedDirectory=true}={}){
  const directory=path.dirname(file);
  await fs.mkdir(directory,{recursive:true,mode:0o700});
  if((await fs.lstat(directory)).isSymbolicLink())throw new Error('Invalid application storage.');
  if(ownedDirectory)await fs.chmod(directory,0o700);
  const temporary=path.join(directory,`.native-${randomUUID()}`);
  let handle;
  try{
    handle=await fs.open(temporary,'wx',0o600);await handle.writeFile(bytes);await handle.sync();await handle.close();handle=null;
    await fs.rename(temporary,file);
  }finally{await handle?.close();await fs.rm(temporary,{force:true});}
}
export async function readPrivate(file,limit){
  const stat=await fs.lstat(file);if(!stat.isFile()||stat.isSymbolicLink()||stat.size>limit)throw new Error('Invalid application storage file.');
  return fs.readFile(file);
}
