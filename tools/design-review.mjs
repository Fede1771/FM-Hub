import {spawnSync} from 'node:child_process';
import {createRequire} from 'node:module';
import {dirname, join} from 'node:path';

const require = createRequire(import.meta.url);
const cli = join(dirname(require.resolve('impeccable/package.json')), 'cli/bin/cli.js');
const result = spawnSync(process.execPath, [cli, 'detect', 'web'], {stdio: 'inherit'});
if (result.error) throw result.error;
if (result.status === 2) {
  console.warn('Impeccable encontró observaciones. Revisalas antes de publicar. Para un control estricto usá npm run design:check.');
} else if (result.status !== 0) {
  throw new Error('Impeccable no pudo completar la revisión (' + (result.signal || result.status) + ')');
}
