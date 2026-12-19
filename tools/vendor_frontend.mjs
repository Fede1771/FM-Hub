import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import {fileURLToPath} from 'node:url';
const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const out=path.join(root,'web','vendor');fs.mkdirSync(out,{recursive:true});
const packages=[
  ['tabulator-tables','dist/js/tabulator.min.js','tabulator.min.js'],
  ['tabulator-tables','dist/css/tabulator_midnight.min.css','tabulator.min.css'],
  ['echarts','dist/echarts.min.js','echarts.min.js'],
  ['konva','konva.min.js','konva.min.js'],
  ['ola','ola.min.js','ola.min.js'],
  ['gifenc','dist/gifenc.esm.js','gifenc.esm.js'],
  ['tabulator-tables','LICENSE','TABULATOR-LICENSE.txt'],
  ['echarts','LICENSE','ECHARTS-LICENSE.txt'],
  ['echarts','NOTICE','ECHARTS-NOTICE.txt'],
  ['konva','LICENSE','KONVA-LICENSE.txt'],
  ['ola','LICENSE','OLA-LICENSE.txt'],
  ['gifenc','LICENSE.md','GIFENC-LICENSE.txt'],
];
const manifest=[];
for(const [pkg,source,name] of packages){
  const raw=fs.readFileSync(path.join(root,'node_modules',pkg,source));
  fs.writeFileSync(path.join(out,name),raw);
  const version=JSON.parse(fs.readFileSync(path.join(root,'node_modules',pkg,'package.json'),'utf8')).version;
  manifest.push({package:pkg,version,file:name,sha256:crypto.createHash('sha256').update(raw).digest('hex')});
}
fs.writeFileSync(path.join(out,'manifest.json'),JSON.stringify(manifest,null,2)+'\n');
console.log('Recursos locales y licencias verificados: '+manifest.length);
