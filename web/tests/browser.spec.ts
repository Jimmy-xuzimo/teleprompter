import fs from 'node:fs/promises'
import {test,expect,type Page} from '@playwright/test'

async function ready(page:Page){
  await page.goto('/')
  await expect(page.getByText('工作区已就绪。')).toBeVisible()
}
async function output(page:Page){
  const popup=page.waitForEvent('popup')
  await page.getByRole('button',{name:'打开输出窗口'}).click()
  const stage=await popup
  await expect(page.getByText('输出已连接',{exact:true})).toBeVisible()
  await expect(stage.locator('.live-output .stage-text')).toContainText('欢迎使用')
  return stage
}
async function countdown(page:Page,value='0'){
  const field=page.getByRole('spinbutton',{name:'开始倒计时 · 秒'})
  await field.fill(value);await field.press('Enter')
}

test('local output mirrors, protects drafts and can reconnect paused after a reload',async({page,context},info)=>{
  await ready(page);await countdown(page)
  if(info.project.name==='edge')await page.screenshot({path:info.outputPath('controller.png')})
  const stage=await output(page)
  await page.getByLabel('水平镜像',{exact:true}).check()
  await expect(stage.locator('.reading-surface')).toHaveCSS('transform','matrix(-1, 0, 0, 1, 0, 0)')
  await page.getByLabel('垂直镜像',{exact:true}).check()
  await expect(stage.locator('.reading-surface')).toHaveCSS('transform','matrix(-1, 0, 0, -1, 0, 0)')
  await page.getByLabel('正向预览',{exact:true}).check()
  await expect(page.locator('.reading-surface')).toHaveCSS('transform','matrix(1, 0, 0, 1, 0, 0)')
  const draft=page.getByLabel('稿件正文'), base=await draft.inputValue()
  await draft.fill(base+'\n\nDRAFT NOT LIVE')
  await expect(stage.locator('.stage-text')).not.toContainText('DRAFT NOT LIVE')
  await page.getByRole('button',{name:'应用正文'}).click()
  await expect(stage.locator('.stage-text')).toContainText('DRAFT NOT LIVE')
  const preview=page.getByLabel('输出预览画面')
  await preview.focus();await page.keyboard.press('ArrowRight')
  await expect(page.getByRole('spinbutton',{name:'滚动速度 · 字 / 分钟'})).toHaveValue('190')
  await context.setOffline(true)
  await page.keyboard.press('Space')
  await expect(page.getByText('正在滚动')).toBeVisible()
  await expect.poll(async()=>stage.locator('.stage-text').evaluate(el=>new DOMMatrix(getComputedStyle(el).transform).m42)).toBeLessThan(-5)
  await page.keyboard.press('b');await expect(stage.locator('.stage-black')).toBeVisible()
  await page.keyboard.press('b');await expect(stage.locator('.stage-black')).toBeHidden()
  await expect(page.locator('.state')).toHaveText('已暂停')
  await context.setOffline(false)
  await page.waitForTimeout(500)
  await page.reload()
  await expect(page.getByText('输出已连接',{exact:true})).toBeVisible()
  await expect(page.locator('.state')).toHaveText('已暂停')
  await expect(stage.locator('.stage-text')).toContainText('DRAFT NOT LIVE')
  await stage.close();await expect(page.getByText('预览排练',{exact:true})).toBeVisible()
})

test('full screen is entered explicitly on the output document',async({page,browserName})=>{
  test.skip(process.platform==='win32'&&browserName==='webkit','Windows Playwright WebKit cannot activate OS fullscreen. Fallback is covered separately.')
  await ready(page)
  const stage=await output(page)
  const supported=await stage.evaluate(()=>document.fullscreenEnabled)
  test.skip(!supported,'This runtime does not expose element fullscreen')
  await stage.getByRole('button',{name:'全屏',exact:true}).click()
  await expect(stage.locator('.output-page')).toHaveClass(/is-fullscreen/)
  await expect(page.getByText('输出已全屏',{exact:true})).toBeVisible()
  if(browserName==='chromium'){
    await stage.evaluate(()=>document.exitFullscreen())
    await expect(page.getByText('已退出全屏，播放暂停。')).toBeVisible()
  }
})

test('a browser fullscreen rejection offers a content-only view and pauses on exit',async({page,context})=>{
  await context.addInitScript(()=>{
    Element.prototype.requestFullscreen=()=>Promise.reject(new DOMException('Blocked','NotAllowedError'))
  })
  await ready(page);await countdown(page)
  const stage=await output(page)
  await stage.getByRole('button',{name:'全屏',exact:true}).click()
  await expect(stage.getByText(/浏览器拒绝了网页全屏/)).toBeVisible()
  await stage.getByRole('button',{name:'纯画面'}).click()
  await expect(stage.locator('.output-bar')).toHaveCount(0)
  await page.getByRole('button',{name:'播放',exact:true}).click()
  await stage.keyboard.press('Escape')
  await expect(stage.locator('.output-bar')).toBeVisible()
  await expect(page.locator('.state')).toHaveText('已暂停')
})

test('the workspace lock rejects competing controllers and the output rejects a competing window',async({page,context})=>{
  await ready(page)
  const stage=await output(page)
  const other=await context.newPage()
  await other.goto('/')
  await expect(other.getByText(/另一个网页已占用主控/)).toBeVisible()
  await other.goto(stage.url())
  await expect(other.getByText(/已有一个输出窗口/)).toBeVisible()
})

test('imports TXT, Markdown and DOCX locally and exchanges a real desktop-format workspace',async({page},info)=>{
  await ready(page)
  async function importOne(name:string,value:Buffer){
    await page.getByRole('button',{name:'导入稿件'}).click()
    const modal=page.locator('dialog')
    await modal.locator('input[type=file]').setInputFiles({name,mimeType:'application/octet-stream',buffer:value})
    await expect(modal.getByText('导入',{exact:true})).toBeEnabled()
    await modal.getByRole('button',{name:'导入',exact:true}).click()
    await expect(page.getByLabel('稿件标题')).toHaveValue(name.replace(/\.[^.]+$/,''))
  }
  await importOne('稿件.txt',Buffer.from('一段导入的正文\n第二行'))
  await expect(page.getByLabel('稿件正文')).toHaveValue('一段导入的正文\n第二行')
  await importOne('示例.md',Buffer.from('# 讲稿标题\n\n1. **章节正文**\n2. [链接](https://example.invalid/)\n'))
  await expect(page.getByLabel('稿件正文')).toHaveValue(/讲稿标题\n\n1\. 章节正文\n2\. 链接/)
  const {zipSync,strToU8}=await import('fflate')
  await importOne('台词.docx',Buffer.from(zipSync({'word/document.xml':strToU8(
    '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Word 条目</w:t></w:r></w:p><w:p><w:pPr><w:numPr/></w:pPr><w:r><w:t>第二段</w:t><w:br/><w:t>同段换行</w:t></w:r></w:p></w:body></w:document>'
  )})))
  await expect(page.getByLabel('稿件正文')).toHaveValue('Word 条目\n• 第二段\n同段换行')
  const desktop=(await fs.readFile(new URL('./desktop-workspace.json',import.meta.url))).toString()
  page.once('dialog',dialog=>void dialog.accept())
  await page.locator('input[accept=".json,application/json"]').setInputFiles({name:'desktop-workspace.json',mimeType:'application/json',buffer:Buffer.from(desktop)})
  await expect(page.getByText('备份已恢复，播放保持暂停。')).toBeVisible()
  const exported=page.waitForEvent('download')
  await page.getByRole('button',{name:'备份',exact:true}).click()
  const download=await exported
  const path=info.outputPath('web-workspace.json')
  await download.saveAs(path)
  const restored=JSON.parse(await fs.readFile(path,'utf-8')), expected=JSON.parse(desktop)
  for(const name of ['version','queue','scripts','style','presets','speed','countdown','keys','wordsPerMinute']){
    expect(restored[name]).toEqual(expected[name])
  }
})
