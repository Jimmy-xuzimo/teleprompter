import {useEffect,useRef,useState,type ChangeEvent,type DragEvent} from 'react'
import {usePrompter,landmarks} from './prompter.ts'
import {Settings} from './settings.tsx'
import {Modal} from './modal.tsx'
import {download,importText} from './import.ts'
import {FILE_LIMIT,TEXT_LIMIT,keyActions,keyBinding,keyCode,prettyKey,makeScript,moveMarkers,lineEndings,parseWorkspace,
  type KeyAction,type Marker,type Script} from './model.ts'

type Dialog='import'|'find'|'marks'|'keys'|'jump'
const fileExt='.txt,.docx,.md'
const keyNames=Object.keys(keyActions) as KeyAction[]
function timeText(seconds:number|null){
  if(seconds===null)return '—'
  const rounded=Math.max(0,Math.floor(seconds)), h=Math.floor(rounded/3600), m=Math.floor(rounded%3600/60), s=rounded%60
  return (h?h+':':'')+String(m).padStart(2,'0')+':'+String(s).padStart(2,'0')
}
const errorText=(err:unknown)=>err instanceof Error?err.message:'操作失败。'
const titleSafe=(text:string)=>text.replace(/[<>:"/\\|?*\x00-\x1f]/g,'_').trim()||'未命名稿件'

export function Controller(){
  const app=usePrompter()
  const {workspace:w,script:s}=app
  const [dialog,setDialog]=useState<Dialog|null>(null)
  const [queueIndex,setQueueIndex]=useState(-1)
  const [file,setFile]=useState<File|null>(null)
  const [legacy,setLegacy]=useState(false)
  const [loaded,setLoaded]=useState<{title:string;text:string}|null>(null)
  const [busy,setBusy]=useState(false)
  const [dialogError,setDialogError]=useState('')
  const [query,setQuery]=useState('')
  const [replacement,setReplacement]=useState('')
  const [matchCase,setMatchCase]=useState(false)
  const [markerName,setMarkerName]=useState('')
  const [keys,setKeys]=useState<Record<string,string>>({})
  const [mapping,setMapping]=useState<KeyAction|null>(null)
  const [jumpIndex,setJumpIndex]=useState(0)
  const editor=useRef<HTMLTextAreaElement>(null)
  const restoreInput=useRef<HTMLInputElement>(null)
  const history=useRef(new Map<string,Array<{draft:string;markers:Marker[]}>>())
  const findOffset=useRef(0)
  const matched=useRef<{start:number;end:number;text:string}|null>(null)
  const lastTyping=useRef<{id:string;at:number}>({id:'',at:0})
  const importGeneration=useRef(0)
  const keyboard=useRef<(e:KeyboardEvent)=>void>(()=>{})

  function closeDialog(){
    ++importGeneration.current
    setDialog(null);setDialogError('');setMapping(null);setBusy(false)
  }
  function openImport(picked:File|null=null){
    setFile(picked);setLoaded(null);setLegacy(false);setDialogError('');setDialog('import')
    if(picked)void parseFile(picked,false)
  }
  async function parseFile(picked:File|null,gb:boolean){
    const token=++importGeneration.current
    setLoaded(null);setDialogError('')
    if(!picked)return
    setBusy(true)
    try{
      const text=await importText(picked,gb)
      if(token===importGeneration.current)setLoaded({title:picked.name.replace(/\.[^.]+$/,''),text})
    }catch(error){if(token===importGeneration.current)setDialogError(errorText(error))}
    finally{if(token===importGeneration.current)setBusy(false)}
  }
  function addScript(entry:Script){
    if(!w)return
    app.change({scripts:[...w.scripts,entry]})
    app.select(entry.id)
    app.setStatus('已添加「'+entry.title+'」。')
  }
  function removeCurrent(){
    if(!w||!s||!window.confirm('删除「'+s.title+'」及对应队列条目？'))return
    const index=w.scripts.indexOf(s), scriptList=w.scripts.filter(item=>item.id!==s.id)
    app.select(scriptList[Math.min(index,scriptList.length-1)]?.id??null,false)
    app.change({scripts:scriptList,queue:w.queue.filter(id=>id!==s.id)})
    history.current.delete(s.id)
  }
  function moveScript(delta:number){
    if(!w||!s)return
    const index=w.scripts.indexOf(s), to=index+delta
    if(to<0||to>=w.scripts.length)return
    const scripts=[...w.scripts]
    ;[scripts[index],scripts[to]]=[scripts[to],scripts[index]]
    app.change({scripts})
  }
  function addQueue(){
    if(!w||!s||w.queue.includes(s.id))return
    app.change({queue:[...w.queue,s.id]});setQueueIndex(w.queue.length)
  }
  function moveQueue(delta:number){
    if(!w||!w.queue[queueIndex]||queueIndex+delta<0||queueIndex+delta>=w.queue.length)return
    const queue=[...w.queue],to=queueIndex+delta
    ;[queue[queueIndex],queue[to]]=[queue[to],queue[queueIndex]]
    app.change({queue});setQueueIndex(to)
  }
  function removeQueue(){
    if(!w||!w.queue[queueIndex])return
    app.change({queue:w.queue.filter((_,i)=>i!==queueIndex)})
    setQueueIndex(Math.min(queueIndex,w.queue.length-2))
  }
  const nextIndex=w ? w.queue.indexOf(w.selected??'')+1 : 0

  function editDraft(text:string,combine=false,newMarkers?:Marker[]){
    if(!s)return
    const draft=lineEndings(text)
    if(draft.length>TEXT_LIMIT){app.setStatus('单篇稿件最多支持 30 万字符。');return}
    if(s.draft===draft)return
    const buffer=history.current.get(s.id)??[]
    const at=performance.now()
    if(!combine||lastTyping.current.id!==s.id||at-lastTyping.current.at>420){
      buffer.push({draft:s.draft,markers:s.markers});history.current.set(s.id,buffer.slice(-25))
    }
    lastTyping.current={id:combine?s.id:'',at}
    app.editScript(s.id,item=>({...item,draft,markers:newMarkers??moveMarkers(item.draft,draft,item.markers)}))
  }
  function undo(){
    if(!s)return
    const previous=history.current.get(s.id)?.pop()
    if(previous){lastTyping.current={id:'',at:0};app.editScript(s.id,item=>({...item,...previous}));editor.current?.focus()}
  }
  function openFind(){
    if(!s)return
    const field=editor.current
    const selected=field?s.draft.slice(field.selectionStart,field.selectionEnd):''
    findOffset.current=field?.selectionEnd??0
    matched.current=null
    setQuery(selected.includes('\n')?'':selected)
    setReplacement('');setDialog('find')
  }
  function findNext(){
    if(!s||!query)return
    const regex=matchExpression(query,matchCase)
    regex.lastIndex=findOffset.current
    const match=regex.exec(s.draft)??regex.exec(s.draft)
    if(!match){matched.current=null;setDialogError('没有匹配项。');return}
    const start=match.index,end=start+match[0].length
    matched.current={start,end,text:match[0]}
    findOffset.current=end
    editor.current?.setSelectionRange(start,end)
    setDialogError('找到第 '+(start+1).toLocaleString()+' 个字符处。')
  }
  function replaceOne(){
    if(!s||!query)return
    const range=matched.current
    if(!range||range.text!==s.draft.slice(range.start,range.end)){findNext();return}
    editDraft(s.draft.slice(0,range.start)+replacement+s.draft.slice(range.end))
    findOffset.current=range.start+replacement.length;matched.current=null
    setDialogError('已替换当前匹配项。')
  }
  function replaceAll(){
    if(!s||!query)return
    const matches=[...s.draft.matchAll(matchExpression(query,matchCase))]
    if(!matches.length){setDialogError('没有匹配项。');return}
    const size=s.draft.length+matches.reduce((diff,match)=>diff+replacement.length-match[0].length,0)
    if(size>TEXT_LIMIT){setDialogError('替换后的稿件会超过 30 万字符。');return}
    let cursor=0
    const chunks:string[]=[]
    for(const item of matches){chunks.push(s.draft.slice(cursor,item.index),replacement);cursor=item.index+item[0].length}
    chunks.push(s.draft.slice(cursor))
    const markers=s.markers.map(mark=>{
      let shift=0
      for(const found of matches){
        if(mark.offset<found.index)break
        if(mark.offset<found.index+found[0].length)return {...mark,offset:found.index+shift}
        shift+=replacement.length-found[0].length
      }
      return {...mark,offset:mark.offset+shift}
    })
    editDraft(chunks.join(''),false,markers)
    findOffset.current=0;matched.current=null;setDialogError('已替换 '+matches.length+' 处。')
  }
  async function restore(event:ChangeEvent<HTMLInputElement>){
    const picked=event.target.files?.[0]
    event.currentTarget.value=''
    if(!picked)return
    try{
      if(picked.size>FILE_LIMIT)throw Error('备份文件不能超过 50 MB。')
      const restored=parseWorkspace(JSON.parse((await picked.text()).replace(/^\uFEFF/,'')))
      if(!window.confirm('用备份替换当前工作区？本地稿件、预设和队列会被替换。'))return
      app.replaceWorkspace(restored);history.current.clear();setQueueIndex(-1)
      app.setStatus('备份已恢复，播放保持暂停。')
    }catch(error){app.setStatus('无法恢复备份。'+errorText(error))}
  }
  function dropped(event:DragEvent){
    if(!event.dataTransfer.files.length||!w)return
    event.preventDefault()
    if(event.dataTransfer.files.length!==1){app.setStatus('请一次拖入一份稿件，以便确认导入预览。');return}
    openImport(event.dataTransfer.files[0])
  }

  keyboard.current=event=>{
    if(!w||event.isComposing||event.keyCode===229)return
    if(dialog==='keys'&&mapping){
      const candidate=keyCode(event)
      if(!candidate){setDialogError('请使用可分配的按键，浏览器保留了部分按键。');return}
      event.preventDefault()
      if(keyNames.some(action=>action!==mapping&&keyBinding(keys,action)===candidate)){
        setDialogError('此键位已分配给另一项操作。');return
      }
      setKeys({...keys,[mapping]:candidate});setMapping(null);setDialogError('');return
    }
    if(dialog)return
    const target=event.target as Element|null
    const inEditor=target===editor.current
    const mod=event.ctrlKey||event.metaKey
    if(inEditor&&mod&&event.key.toLowerCase()==='z'&&!event.shiftKey){event.preventDefault();undo();return}
    if(inEditor&&mod&&event.key.toLowerCase()==='f'){event.preventDefault();openFind();return}
    if(target?.closest('input,textarea,select,[contenteditable="true"]'))return
    const candidate=keyCode(event)
    const action=keyNames.find(name=>keyBinding(w.keys,name)===candidate)
    if(action){event.preventDefault();if(!event.repeat||!['play','black','escape'].includes(action))app.command(action)}
  }
  useEffect(()=>{
    const listener=(event:KeyboardEvent)=>keyboard.current(event)
    window.addEventListener('keydown',listener)
    return ()=>window.removeEventListener('keydown',listener)
  },[])

  const associated=w?.queue[queueIndex]
  const currentIndex=w&&s?w.scripts.indexOf(s):-1
  const pending=s&&(s.live!==s.draft||JSON.stringify(s.markers)!==JSON.stringify(s.liveMarkers))
  const playbackText=app.black?'已黑屏':app.sample.countdown?'倒计时 '+app.sample.countdown:app.sample.rolling?w?.manual?'手动模式':'正在滚动':app.sample.ended?'已到稿尾':'已暂停'
  const choices=dialog==='jump'&&s?landmarks(s):[]

  return <section className="workspace" onDragOver={ev=>{if(w&&ev.dataTransfer.types.includes('Files'))ev.preventDefault()}} onDrop={dropped}>
    <header className="topbar">
      <div className="brand"><div className="brand-icon" aria-hidden="true"><i/><i/><i/></div>
        <div><h1>扩展屏提词器</h1><p>提词主控</p></div>
      </div>
      <div className="top-actions">
        <button className="secondary" disabled={!w} onClick={()=>{setKeys({...w!.keys});setDialog('keys')}}>快捷键</button>
        <button className="secondary" disabled={!w} onClick={()=> {
          if(w)download('提词器备份-'+new Date().toISOString().slice(0,10)+'.json',JSON.stringify(w,null,2),'application/json')
        }}>备份</button>
        <button className="secondary" disabled={!app.ownWorkspace} onClick={()=>restoreInput.current?.click()}>恢复备份</button>
        <input ref={restoreInput} type="file" hidden accept=".json,application/json" onChange={event=>void restore(event)}/>
        <button className={app.output?'secondary accent-outline':'accent'} disabled={!w} onClick={app.output?app.closeOutput:app.openOutput}>
          {app.output?'退出输出':'打开输出窗口'}
        </button>
      </div>
    </header>

    <div className="workspace-grid">
      <aside className="library panel">
        <div className="panel-heading"><h2>稿件库</h2><span>{w?.scripts.length??0} 篇</span></div>
        <div className="library-tools">
          <button className="secondary" disabled={!w} onClick={()=>addScript(makeScript('未命名稿件'))}>新建</button>
          <button className="secondary" disabled={!w} onClick={()=>openImport()}>导入稿件</button>
        </div>
        <div className="list script-list" aria-label="稿件库">
          {w?.scripts.length?w.scripts.map(item=><button type="button" className={'list-choice'+(item.id===s?.id?' chosen':'')}
            key={item.id} aria-pressed={item.id===s?.id} onClick={()=>app.select(item.id)}>
            <span>{item.title}</span><small>{item.draft.length.toLocaleString()} 字符</small>
          </button>):<p className="empty-list">新建或导入一篇稿件。</p>}
        </div>
        <div className="button-grid library-tools">
          <button className="secondary" disabled={!s} onClick={()=>s&&addScript({...makeScript(s.title+'（副本）',s.live),draft:s.draft,
            markers:s.markers.map(m=>({...m})),liveMarkers:s.liveMarkers.map(m=>({...m})),position:{...s.position}})}>复制</button>
          <button className="secondary" disabled={!s} onClick={()=>s&&download(titleSafe(s.title)+'.txt',s.draft,'text/plain;charset=utf-8')}>导出</button>
          <button className="secondary" disabled={!s} onClick={removeCurrent}>删除</button>
          <button className="secondary" disabled={currentIndex<1} onClick={()=>moveScript(-1)}>上移稿件</button>
          <button className="secondary" disabled={currentIndex<0||currentIndex===(w?.scripts.length??0)-1} onClick={()=>moveScript(1)}>下移稿件</button>
          <button className="secondary" disabled={!s||!w||w.queue.includes(s.id)} onClick={addQueue}>加入队列</button>
        </div>
        <div className="panel-heading queue-heading"><h2>播放队列</h2><span>{w?.queue.length??0} 篇</span></div>
        <div className="list queue-list" aria-label="播放队列">
          {w?.queue.length?w.queue.map((id,i)=><button type="button" key={id+'-'+i} className={'list-choice'+(i===queueIndex?' chosen':'')}
            aria-pressed={i===queueIndex} onClick={()=>setQueueIndex(i)} onDoubleClick={()=>app.select(id)}>
            <span>{i+1}. {w.scripts.find(item=>item.id===id)?.title}</span>{id===s?.id&&<small>当前</small>}
          </button>):<p className="empty-list">加入稿件后按顺序切换。</p>}
        </div>
        <div className="button-grid library-tools">
          <button className="secondary" disabled={!associated||queueIndex<1} onClick={()=>moveQueue(-1)}>上移队列</button>
          <button className="secondary" disabled={!associated||queueIndex>=(w?.queue.length??0)-1} onClick={()=>moveQueue(1)}>下移队列</button>
          <button className="secondary" disabled={!associated} onClick={removeQueue}>移出队列</button>
          <button className="secondary" disabled={!associated} onClick={()=>app.select(associated!)}>切到选中</button>
          <button className="secondary next" disabled={!w?.queue[nextIndex]} onClick={()=>{
            const next=w?.queue[nextIndex]
            if(next&&window.confirm('切换到下一稿「'+w!.scripts.find(item=>item.id===next)?.title+'」？'))app.select(next,false)
          }}>下一稿</button>
        </div>
      </aside>

      <section className="center-column">
        <section className="panel preview-panel">
          <div className="panel-heading">
            <h2>输出预览</h2>
            <label className="inline-check"><input type="checkbox" checked={w?.straightPreview??false} disabled={!w}
              onChange={event=>app.change({straightPreview:event.target.checked},'layout')}/>正向预览</label>
          </div>
          <div ref={app.preview} className="preview-screen" tabIndex={0} aria-label="输出预览画面"/>
          <div className="transport">
            <div className="transport-top">
              <strong className={'state '+(app.sample.rolling?'running':'')}>{playbackText}</strong>
              <span className="clock">已播 {timeText(app.sample.elapsed)}<span aria-hidden="true"> / </span>剩余 {timeText(app.remaining)}</span>
            </div>
            <input className="timeline" aria-label="播放进度" type="range" min={0} max={app.tail||1} value={app.sample.position}
              step="any" disabled={!s?.live||!app.tail} onChange={event=>app.seek(+event.target.value)}/>
            <div className="actions controls">
              <button className="accent" disabled={!s?.live.trim()||app.black} onClick={()=>app.command('play')}>{app.sample.rolling||app.sample.countdown?'暂停':'播放'}</button>
              <button className="secondary" disabled={!s?.live} onClick={()=>app.command('start')}>稿首</button>
              <button className="secondary" disabled={!s?.live} onClick={()=>app.command('up')}>上一行</button>
              <button className="secondary" disabled={!s?.live} onClick={()=>app.command('down')}>下一行</button>
              <button className="secondary" disabled={!w} onClick={()=>app.command('black')}>{app.black?'恢复显示':'黑屏'}</button>
              <button className="secondary" disabled={!s?.live.trim()} onClick={()=>{setJumpIndex(0);setDialog('jump')}}>跳转…</button>
            </div>
          </div>
          {app.pendingOutput&&!app.output&&<div className="connection-tip"><a href={app.pageUrl} target="_blank" rel="noopener noreferrer">手动打开输出链接</a>
            <span>在同一浏览器配置文件打开，拖到扩展屏后点全屏。</span></div>}
        </section>

        <section className="panel editor-panel">
          <div className="panel-heading"><h2>稿件编辑</h2>{s&&<span className={pending?'draft-pending':''}>{pending?'草稿待应用':s.draft.length.toLocaleString()+' 字符'}</span>}</div>
          <div className="editor-body">
            <input className="script-title" aria-label="稿件标题" value={s?.title??''} maxLength={120}
              disabled={!s} placeholder="稿件标题" onChange={event=>s&&app.editScript(s.id,item=>({...item,title:event.target.value}))}
              onBlur={()=>s&&!s.title.trim()&&app.editScript(s.id,item=>({...item,title:'未命名稿件'}))}/>
            <textarea aria-label="稿件正文" ref={editor} value={s?.draft??''} disabled={!s}
              placeholder="新建稿件后，在这里输入或粘贴正文。" onChange={event=>editDraft(event.target.value,true)}/>
            <div className="actions editor-actions">
              <button className={pending?'accent':'secondary'} disabled={!pending} onClick={app.commitDraft}>应用正文</button>
              <button className="secondary" disabled={!s||!history.current.get(s.id)?.length} onClick={undo}>撤销</button>
              <button className="secondary" disabled={!s} onClick={openFind}>查找替换…</button>
              <button className="secondary" disabled={!s} onClick={()=>{setMarkerName('');setDialog('marks')}}>标记…</button>
            </div>
          </div>
        </section>
      </section>

      {w?<Settings app={app}/>:<div className="panel settings"><div className="panel-heading"><h2>显示设置</h2></div></div>}
    </div>
    <footer className="statusbar">
      <span role="status">{app.status}</span>
      <span className="connection-state">{app.output?(app.output.fullscreen?'输出已全屏':'输出已连接'):'预览排练'}</span>
      <span>{app.saving}</span>
    </footer>

    {dialog==='import'&&<Modal title="导入稿件" close={closeDialog}>
      <label className="field">选择 TXT、DOCX 或 Markdown<input type="file" accept={fileExt} onChange={event=>{
        const picked=event.target.files?.[0]??null;setFile(picked);void parseFile(picked,legacy)
      }}/></label>
      {file&&<p className="subtle">{file.name}</p>}
      <label className="toggle"><input type="checkbox" checked={legacy} onChange={event=>{
        setLegacy(event.target.checked);if(file)void parseFile(file,event.target.checked)
      }}/>TXT 使用 GB18030（旧版中文编码）</label>
      {busy&&<p role="status">正在读取稿件…</p>}
      {loaded&&<><p className="subtle">{loaded.text.length.toLocaleString()} 字符 · 导入预览</p><pre className="import-preview">{loaded.text.slice(0,14000)}{loaded.text.length>14000?'\n…':''}</pre></>}
      {dialogError&&<p className="notice" role="status">{dialogError}</p>}
      <div className="dialog-actions"><button className="secondary" onClick={closeDialog}>取消</button>
        <button className="accent" disabled={!loaded||busy} onClick={()=>{if(loaded){addScript(makeScript(loaded.title,loaded.text));closeDialog()}}}>导入</button>
      </div>
    </Modal>}

    {dialog==='find'&&<Modal title="查找替换" close={()=>{closeDialog();editor.current?.focus()}}>
      <label className="field">查找<input autoFocus value={query} onChange={event=>{setQuery(event.target.value);matched.current=null}}
        onKeyDown={event=>{if(event.key==='Enter')findNext()}}/></label>
      <label className="field">替换为<input value={replacement} onChange={event=>setReplacement(event.target.value)}/></label>
      <label className="toggle"><input type="checkbox" checked={matchCase} onChange={event=>{setMatchCase(event.target.checked);matched.current=null}}/>区分大小写</label>
      {matched.current&&s&&<pre className="import-preview">{s.draft.slice(Math.max(0,matched.current.start-70),matched.current.end+90)}</pre>}
      {dialogError&&<p className="notice" role="status">{dialogError}</p>}
      <div className="dialog-actions">
        <button className="secondary" onClick={findNext} disabled={!query}>查找下一个</button>
        <button className="secondary" onClick={replaceOne} disabled={!query}>替换当前</button>
        <button className="accent" onClick={replaceAll} disabled={!query}>全部替换</button>
      </div>
    </Modal>}

    {dialog==='marks'&&s&&<Modal title="稿件标记" close={closeDialog}>
      <form onSubmit={event=>{
        event.preventDefault()
        const name=markerName.trim()
        if(!name)return
        const offset=editor.current?.selectionStart??0
        const mark={name,offset}
        if(!s.markers.some(item=>item.offset===offset&&item.name===name))app.editScript(s.id,item=>({...item,markers:[...item.markers,mark]}))
        setMarkerName('')
      }}>
        <label className="field">在当前光标处添加标记<input autoFocus required maxLength={80} value={markerName} onChange={event=>setMarkerName(event.target.value)}/></label>
        <button className="secondary">添加标记</button>
      </form>
      <ul className="markers">{s.markers.map((m,i)=><li key={i}>
        <button className="secondary" onClick={()=>{closeDialog();editor.current?.focus();editor.current?.setSelectionRange(m.offset,m.offset)}}>{m.name}</button>
        <small>字符 {m.offset+1}</small>
        <button className="secondary" onClick={()=>app.editScript(s.id,item=>({...item,markers:item.markers.filter((_,j)=>j!==i)}))}>删除</button>
      </li>)}</ul>
      <p className="subtle">标记随「应用正文」更新到提词输出。</p>
    </Modal>}

    {dialog==='jump'&&<Modal title="跳到段落或标记" close={closeDialog}>
      <label className="field">读稿位置<select size={Math.min(Math.max(choices.length,2),12)} value={jumpIndex} onChange={event=>setJumpIndex(+event.target.value)}>
        {choices.map((item,i)=><option key={i} value={i}>{item.marker?'◆ ':''}{item.name}</option>)}
      </select></label>
      <div className="dialog-actions"><button className="accent" disabled={!choices[jumpIndex]} onClick={()=>{
        if(choices[jumpIndex])app.goToAnchor({offset:choices[jumpIndex].offset,fraction:0});closeDialog()
      }}>跳转</button></div>
    </Modal>}

    {dialog==='keys'&&<Modal title="快捷键" close={closeDialog}>
      <p className="subtle">选择动作再按下新键。主控获得焦点时接收快捷键。</p>
      <div className="key-list">{keyNames.map(action=><div className="key-line" key={action}>
        <span>{keyActions[action][0]}</span>
        <button className="secondary" aria-label={'设置'+keyActions[action][0]} onClick={()=>{setMapping(action);setDialogError('')}}>
          {mapping===action?'请按键…':prettyKey(keyBinding(keys,action))}
        </button>
      </div>)}</div>
      {dialogError&&<p className="notice" role="status">{dialogError}</p>}
      <div className="dialog-actions"><button className="secondary" onClick={()=>{setKeys({});setMapping(null);setDialogError('')}}>恢复默认</button>
        <button className="accent" disabled={!!mapping} onClick={()=>{app.change({keys});closeDialog()}}>保存快捷键</button>
      </div>
    </Modal>}
  </section>
}

function matchExpression(query:string,matchCase:boolean){
  return new RegExp(query.replace(/[.*+?^${}()|[\]\\]/g,'\\$&'),matchCase?'g':'gi')
}
