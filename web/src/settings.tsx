import {useEffect,useState} from 'react'
import {clamp,defaultStyle,formatColor,numericStyle,type Style} from './model.ts'
import type {Prompter} from './prompter.ts'
import {webWindow} from './session.ts'
import {Modal} from './modal.tsx'

export function Numeric({label,value,low,high,step,change}:{label:string;value:number;low:number;high:number;step:number;change:(value:number)=>void}){
  const [draft,setDraft]=useState(String(value))
  useEffect(()=>setDraft(String(value)),[value])
  function commit(){
    const parsed=Number(draft)
    const next=draft.trim()&&Number.isFinite(parsed)?clamp(parsed,low,high):value
    setDraft(String(next));if(next!==value)change(next)
  }
  return <div className="number-field">
    <label><span>{label}</span><input type="number" aria-label={label} min={low} max={high} step={step} value={draft}
      onChange={event=>setDraft(event.target.value)} onBlur={commit} onKeyDown={event=>{if(event.key==='Enter')event.currentTarget.blur()}}/></label>
    <input type="range" aria-label={label+'滑杆'} min={low} max={high} step={step} value={value} onChange={event=>change(+event.target.value)}/>
  </div>
}

const labels:Record<keyof typeof numericStyle,string>={
  size:'字号 · px',line:'行距 · 倍率',letter:'字距 · px',paragraph:'段距 · px',top:'上留白 · %',bottom:'下留白 · %',
  left:'左留白 · %',right:'右留白 · %',width:'阅读区宽度 · %',guidePosition:'阅读位置 · %',focusHeight:'阅读区域高度 · %',
  guideOpacity:'标线强度 · %',highlightOpacity:'高亮强度 · %',dimOpacity:'弱化强度 · %',
}
const defaultFonts=['Microsoft YaHei','Microsoft YaHei UI','PingFang SC','Noto Sans CJK SC','Source Han Sans SC','SimHei','SimSun','Songti SC','Segoe UI','Arial','Helvetica','Georgia','Verdana','Monaco']
type NumericKey=keyof typeof numericStyle
type ToggleKey='mirrorX'|'mirrorY'|'guide'|'highlight'|'dim'

export function Settings({app}:{app:Prompter}){
  const [localFonts,setLocalFonts]=useState<string[]>([])
  const [saveOpen,setSaveOpen]=useState(false)
  const [presetName,setPresetName]=useState('')
  const [presetIndex,setPresetIndex]=useState('')
  const [fontDraft,setFontDraft]=useState(app.workspace?.style.font??defaultStyle.font)
  useEffect(()=>setFontDraft(app.workspace?.style.font??defaultStyle.font),[app.workspace?.style.font])
  const w=app.workspace
  if(!w)return null
  const patch=<K extends keyof Style>(key:K,value:Style[K])=>app.change({style:{...w.style,[key]:value}},'layout')
  const numberField=(key:NumericKey)=> <Numeric key={key} label={labels[key]} value={w.style[key]} low={numericStyle[key][0]} high={numericStyle[key][1]} step={numericStyle[key][2]} change={value=>patch(key,value)}/>
  const toggle=(key:ToggleKey,label:string)=> <label className="toggle" key={key}><input type="checkbox" checked={w.style[key]} onChange={event=>patch(key,event.target.checked)}/>{label}</label>
  const colorField=(key:'foreground'|'background'|'guideColor',label:string)=> <label className="color-field" key={key}><span>{label}</span><input aria-label={label} type="color" value={w.style[key]} onChange={event=>{if(formatColor(event.target.value))patch(key,event.target.value)}}/><code>{w.style[key].toUpperCase()}</code></label>
  async function findFonts(){
    try{
      const result=await webWindow.queryLocalFonts?.()
      if(result)setLocalFonts([...new Set(result.map(font=>font.family))].sort())
      else app.setStatus('当前浏览器可手动输入字体名称。')
    }catch{app.setStatus('未获得本机字体访问权限，仍可手动输入字体名称。')}
  }
  const index=presetIndex===''?-1:Number(presetIndex)
  const picked=w.presets[index]
  return <aside className="settings panel" aria-label="输出与排版设置">
    <div className="panel-heading"><h2>显示设置</h2></div>
    <div className="settings-scroller">
      <details open>
        <summary>输出屏与播放</summary>
        <div className="settings-group">
          <div className="row"><button className="secondary" onClick={()=>void app.discover()}>识别显示器</button>
          <p className="subtle">{app.screens.length ? app.screens.length+' 块屏幕' : '默认手动拖窗'}</p></div>
          {app.screens.length>0&&<label className="field">输出屏<select value={app.chosen} onChange={event=>app.setChosen(+event.target.value)}>
            {app.screens.map((screen,i)=><option key={i} value={i}>{screen.label||'显示器 '+(i+1)} · {screen.width} × {screen.height}{screen.isPrimary?' · 主屏':''}</option>)}
          </select></label>}
          <label className="field">速度单位<select value={w.useWordsPerMinute?'wpm':'px'} onChange={event=>app.change({useWordsPerMinute:event.target.value==='wpm'},'speed')}>
            <option value="wpm">字 / 分钟</option><option value="px">像素 / 秒</option>
          </select></label>
          <Numeric key={w.useWordsPerMinute?'wpm':'px'} label={w.useWordsPerMinute?'滚动速度 · 字 / 分钟':'滚动速度 · 像素 / 秒'}
            value={w.useWordsPerMinute?w.wordsPerMinute:w.speed} low={w.useWordsPerMinute?30:10} high={w.useWordsPerMinute?900:480} step={1}
            change={value=>app.change(w.useWordsPerMinute?{wordsPerMinute:Math.round(value)}:{speed:value},'speed')}/>
          <Numeric label="开始倒计时 · 秒" value={w.countdown} low={0} high={15} step={1} change={value=>app.change({countdown:Math.round(value)})}/>
          <label className="toggle"><input type="checkbox" checked={w.manual} onChange={event=>app.change({manual:event.target.checked},'manual')}/>仅手动滚动</label>
        </div>
      </details>
      <details open>
        <summary>字体与排版</summary>
        <div className="settings-group">
          <label className="field">字体<input list="font-options" value={fontDraft} maxLength={160} onChange={event=>setFontDraft(event.target.value)}
            onBlur={()=>{const value=fontDraft.trim();if(value)patch('font',value);else setFontDraft(w.style.font)}} onKeyDown={event=>{if(event.key==='Enter')event.currentTarget.blur()}}/></label>
          <datalist id="font-options">{[...new Set([...defaultFonts,...localFonts,w.style.font])].map(font=><option key={font} value={font}/>)}</datalist>
          {typeof webWindow.queryLocalFonts==='function'&&<button className="secondary" onClick={()=>void findFonts()}>读取本机字体</button>}
          {numberField('size')}
          <label className="field">字重<select value={w.style.weight} onChange={event=>patch('weight',event.target.value)}>
            <option value="400">常规</option><option value="500">中等</option><option value="600">半粗</option><option value="700">粗体</option>
          </select></label>
          {numberField('line')}{numberField('letter')}{numberField('paragraph')}
          <label className="field">文字对齐<select value={w.style.align} onChange={event=>patch('align',event.target.value)}>
            <option value="left">左对齐</option><option value="center">居中</option><option value="right">右对齐</option><option value="justify">两端对齐</option>
          </select></label>
          {colorField('foreground','文字颜色')}{colorField('background','背景颜色')}
        </div>
      </details>
      <details>
        <summary>留白与阅读区域</summary>
        <div className="settings-group">{(['width','top','bottom','left','right'] as const).map(numberField)}</div>
      </details>
      <details open>
        <summary>镜像与阅读辅助</summary>
        <div className="settings-group">
          {toggle('mirrorX','水平镜像')}{toggle('mirrorY','垂直镜像')}
          {toggle('guide','阅读位置标线')}{toggle('highlight','当前区域高亮')}{toggle('dim','弱化上下区域')}
          {(['guidePosition','focusHeight','guideOpacity','highlightOpacity','dimOpacity'] as const).map(numberField)}
          {colorField('guideColor','标线与高亮色')}
        </div>
      </details>
      <details>
        <summary>排版预设</summary>
        <div className="settings-group">
          <label className="field">选择预设<select value={presetIndex} onChange={event=>setPresetIndex(event.target.value)}>
            <option value="">请选择</option>{w.presets.map((p,i)=><option value={i} key={i}>{p.name}</option>)}
          </select></label>
          <div className="button-grid">
            <button className="secondary" onClick={()=>{setPresetName(picked?.name??'');setSaveOpen(true)}}>另存预设</button>
            <button className="secondary" disabled={!picked} onClick={()=>app.change({style:{...picked.style}},'layout')}>应用</button>
            <button className="secondary" disabled={!picked} onClick={()=>{
              if(picked&&window.confirm('删除排版预设「'+picked.name+'」？')){
                app.change({presets:w.presets.filter((_,i)=>i!==index)});setPresetIndex('')
              }
            }}>删除</button>
            <button className="secondary" onClick={()=>app.change({style:{...defaultStyle}},'layout')}>默认排版</button>
          </div>
        </div>
      </details>
    </div>
    {saveOpen&&<Modal title="保存排版预设" close={()=>setSaveOpen(false)}>
      <form onSubmit={event=>{
        event.preventDefault()
        const name=presetName.trim()
        if(!name)return
        const old=w.presets.findIndex(p=>p.name===name)
        if(old>=0&&!window.confirm('覆盖同名预设「'+name+'」？'))return
        const preset={name,style:{...w.style}}
        const list=old>=0?w.presets.map((p,i)=>i===old?preset:p):[...w.presets,preset]
        app.change({presets:list});setPresetIndex(String(old>=0?old:list.length-1));setSaveOpen(false)
      }}>
        <label className="field">预设名称<input autoFocus required maxLength={60} value={presetName} onChange={event=>setPresetName(event.target.value)}/></label>
        <div className="dialog-actions"><button type="button" className="secondary" onClick={()=>setSaveOpen(false)}>取消</button><button className="accent">保存</button></div>
      </form>
    </Modal>}
  </aside>
}
