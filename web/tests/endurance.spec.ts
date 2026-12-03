import {test,expect} from '@playwright/test'

test('100000 characters, continuous scrolling for ten network-free minutes',async({page,context})=>{
  test.setTimeout(640_000)
  await page.goto('/')
  await expect(page.getByText('工作区已就绪。')).toBeVisible()
  const sample='长稿压力测试。Stage timing → Media 01234。用于核对排版和稳定滚动。\n'
  const text=sample.repeat(Math.ceil(100000/sample.length)).slice(0,100000)
  await page.getByRole('button',{name:'导入稿件'}).click()
  const modal=page.locator('dialog')
  await modal.locator('input[type=file]').setInputFiles({name:'10万字.txt',mimeType:'text/plain',buffer:Buffer.from(text)})
  await modal.getByRole('button',{name:'导入',exact:true}).click()
  const popup=page.waitForEvent('popup')
  await page.getByRole('button',{name:'打开输出窗口'}).click()
  const stage=await popup
  await expect(stage.locator('.stage-text')).toContainText('长稿压力测试')
  await expect(page.getByText('输出已连接',{exact:true})).toBeVisible()
  await page.getByLabel('速度单位').selectOption('px')
  const countdown=page.getByRole('spinbutton',{name:'开始倒计时 · 秒'})
  await countdown.fill('0');await countdown.press('Enter')
  await context.setOffline(true)
  await page.getByRole('button',{name:'播放',exact:true}).click()
  const began=performance.now()
  const position=()=>stage.locator('.stage-text').evaluate(el=>-new DOMMatrix(getComputedStyle(el).transform).m42)
  for(let minute=1;minute<=10;minute++){
    const target=began+minute*60_000
    while(performance.now()<target)await new Promise(resolve=>setTimeout(resolve,Math.max(1,Math.min(1500,target-performance.now()))))
    const px=await position(), elapsed=(performance.now()-began)/1000
    expect(Math.abs(px-elapsed*64)).toBeLessThan(150)
    console.log('ENDURANCE',minute,elapsed.toFixed(2),px.toFixed(2))
  }
  await page.getByRole('button',{name:'暂停',exact:true}).click()
  await expect(page.locator('.state')).toHaveText('已暂停')
  await stage.close()
})
