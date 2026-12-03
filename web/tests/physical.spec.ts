import {test,expect} from '@playwright/test'

test('one actual Windows extension displays the fullscreen output and keeps remote controls',async({page,context,baseURL})=>{
  await page.goto('/')
  await expect(page.getByText('工作区已就绪。')).toBeVisible()
  const cdp=await context.newCDPSession(page)
  const mainWindow=await cdp.send('Browser.getWindowForTarget')
  await cdp.send('Browser.setWindowBounds',{windowId:mainWindow.windowId,bounds:{left:40,top:70,width:1280,height:870}})
  const target=await cdp.send('Target.getTargetInfo')
  await cdp.send('Browser.setPermission',{
    permission:{name:'window-management'},setting:'granted',origin:baseURL,
    browserContextId:target.targetInfo.browserContextId
  })
  await page.getByRole('button',{name:'识别显示器'}).click()
  await expect(page.getByLabel('输出屏')).toBeVisible()
  const displays=await page.evaluate(async()=>{
    const extendedWindow=window as Window & {getScreenDetails:()=>Promise<{screens:Array<{label:string;left:number;top:number;width:number;height:number;isPrimary:boolean}>}>}
    const result=await extendedWindow.getScreenDetails()
    return result.screens.map(screen=>({
      label:screen.label,left:screen.left,top:screen.top,width:screen.width,height:screen.height,isPrimary:screen.isPrimary
    }))
  })
  const ext=displays.find(item=>!item.isPrimary)
  test.skip(!ext,'An actual extension is not connected')
  const expected=ext!
  const countdown=page.getByRole('spinbutton',{name:'开始倒计时 · 秒'})
  await countdown.fill('0');await countdown.press('Enter')
  await page.getByLabel('输出屏').selectOption(String(displays.indexOf(expected)))
  const popup=page.waitForEvent('popup')
  await page.getByRole('button',{name:'打开输出窗口'}).click()
  const stage=await popup
  await expect(stage.locator('.stage-text')).toContainText('欢迎使用')
  const isOnScreen=()=>stage.evaluate(({left,top,width,height})=>
    window.screenX>=left-20&&window.screenX<left+width&&window.screenY>=top-20&&window.screenY<top+height,
    expected)
  if(!await isOnScreen()){
    console.log('Browser did not place the popup automatically.',expected,await stage.evaluate(()=>({x:screenX,y:screenY})))
    // Move the isolated test window as a user would when automatic placement is unavailable.
    const outputCdp=await context.newCDPSession(stage)
    const outputWindow=await outputCdp.send('Browser.getWindowForTarget')
    await outputCdp.send('Browser.setWindowBounds',{windowId:outputWindow.windowId,bounds:{left:expected.left+20,top:expected.top+20,width:1000,height:700}})
  }
  await expect.poll(isOnScreen).toBe(true)
  const mainIsOutsideExtension=await page.evaluate(({left,top,width,height})=>
    !(window.screenX>=left&&window.screenX<left+width&&window.screenY>=top&&window.screenY<top+height),expected)
  expect(mainIsOutsideExtension).toBe(true)
  await stage.getByRole('button',{name:'全屏',exact:true}).click()
  await expect(stage.locator('.output-page')).toHaveClass(/is-fullscreen/)
  await expect.poll(isOnScreen).toBe(true)
  await page.bringToFront()
  await page.getByLabel('输出预览画面').focus()
  await page.keyboard.press('Space')
  await expect(page.getByText('正在滚动')).toBeVisible()
  await expect(stage.locator('.output-page')).toHaveClass(/is-fullscreen/)
  await page.keyboard.press('b')
  await expect(stage.locator('.stage-black')).toBeVisible()
  await page.keyboard.press('b')
  await expect(stage.locator('.stage-black')).toBeHidden()
  console.log('PHYSICAL EXTENSION',expected.label,expected.left,expected.top,expected.width,expected.height)
})
