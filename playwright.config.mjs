import {defineConfig} from '@playwright/test';
import fs from 'node:fs';
const python=process.env.PYTHON_BIN||(process.platform==='win32'&&fs.existsSync('.venv/Scripts/python.exe')?'.venv/Scripts/python.exe':'python');
export default defineConfig({
  testDir:'./tests/ui',fullyParallel:false,workers:1,timeout:30000,
  globalTeardown:'./tests/ui/stop-browser-host.mjs',
  expect:{timeout:10000},reporter:[['list'],['html',{open:'never'}]],
  use:{baseURL:'http://127.0.0.1:9878',trace:'retain-on-failure',screenshot:'only-on-failure',
    launchOptions:process.env.CHROME_BIN?{executablePath:process.env.CHROME_BIN}:{}},
  projects:[{name:'desktop',use:{viewport:{width:1440,height:1000}}},{name:'mobile',use:{viewport:{width:420,height:860},isMobile:true,hasTouch:true}}],
  webServer:{command:`"${python}" -B tests/browser_host.py .tmp/playwright .tmp/playwright/server.json 9878`,url:'http://127.0.0.1:9878/api/status',timeout:60000,reuseExistingServer:false}
});
