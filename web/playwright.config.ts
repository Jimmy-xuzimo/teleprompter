import {defineConfig} from '@playwright/test'
import {existsSync} from 'node:fs'

const short=['browser.spec.ts'], edge='C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'
const chrome='C:/Program Files/Google/Chrome/Application/chrome.exe'
const port=Number(process.env.TELEPROMPTER_TEST_PORT??4701)
const origin='http://127.0.0.1:'+port
export default defineConfig({
  testDir:'tests',
  timeout:35_000,
  fullyParallel:false,
  workers:1,
  reporter:'list',
  use:{baseURL:origin,viewport:{width:1380,height:900},trace:'retain-on-failure',acceptDownloads:true},
  webServer:{command:'npm run preview -- --host 127.0.0.1 --port '+port+' --strictPort',url:origin,reuseExistingServer:!process.env.CI,timeout:20_000},
  projects:[
    {name:'edge',testMatch:short,testIgnore:'**/endurance.spec.ts',use:{browserName:'chromium',launchOptions:process.platform==='win32'?{executablePath:edge}: {}}},
    ...(existsSync(chrome)?[{name:'chrome',testMatch:short,testIgnore:'**/endurance.spec.ts',use:{browserName:'chromium' as const,launchOptions:{executablePath:chrome}}}]:[]),
    {name:'firefox',testMatch:short,testIgnore:'**/endurance.spec.ts',use:{browserName:'firefox'}},
    {name:'webkit',testMatch:short,testIgnore:'**/endurance.spec.ts',use:{browserName:'webkit'}},
    {name:'endurance',testMatch:'**/endurance.spec.ts',use:{browserName:'chromium',launchOptions:process.platform==='win32'?{executablePath:edge}: {}}},
    ...(process.env.TELEPROMPTER_PHYSICAL==='1'&&existsSync(edge)?[{name:'physical',testMatch:'**/physical.spec.ts',use:{browserName:'chromium' as const,viewport:null,headless:false,
      launchOptions:{executablePath:edge}}}]:[]),
  ],
})
