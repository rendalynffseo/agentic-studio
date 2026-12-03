import fs from 'node:fs';
import path from 'node:path';

// Resolve symlinks without walking every parent folder. Node's default realpath checks
// C:\Users\<name> and similar parents one by one, which the Codex sandbox on some PCs
// forbids (EPERM). The native call asks Windows for the final path of the target only.
export function realpath(target){
 try{return fs.realpathSync.native(target);}catch(error){
  if(error.code==='ENOENT'||error.code==='ENOTDIR')throw error;
  try{return fs.realpathSync(target);}catch(inner){
   if(inner.code!=='EPERM'&&inner.code!=='EACCES')throw inner;
   const resolved=path.resolve(target);fs.statSync(resolved);return resolved;
  }
 }
}
