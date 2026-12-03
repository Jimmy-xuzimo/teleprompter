import {useEffect,useRef,useState} from 'react'
import {idle,now,readMotion,rebase,type Motion} from './clock.ts'
import {clamp,countUnits,originAnchor,moveMarkers,speedFor,type Anchor,type KeyAction,type Script,type Workspace} from './model.ts'
import {createStage,type FrameSize,type Layout,type Stage} from './renderer/stage.ts'
import {loadWorkspace,saveWorkspace} from './storage.ts'
import {acquire,afterPeerLeaves,connect,controllerSession,outputUrl,sessionLease,webWindow,type Connection,type OutputScreen,type ScreensInfo} from './session.ts'

type Output = {peer:string;size:FrameSize;fullscreen:boolean}
const nominal:FrameSize={width:1920,height:1080}

export function usePrompter(){
  const preview=useRef<HTMLDivElement>(null)
  const renderer=useRef<Stage|null>(null)
  const library=useRef<Workspace|null>(null)
  const [workspace,setWorkspace]=useState<Workspace|null>(null)
  const [ownWorkspace,setOwnWorkspace]=useState(false)
  const [status,setStatus]=useState('正在打开本地工作区…')
  const [saving,setSaving]=useState('')
  const [output,setOutput]=useState<Output|null>(null)
  const [pendingOutput,setPendingOutput]=useState(false)
  const [screens,setScreens]=useState<OutputScreen[]>([])
  const [outputSize,setOutputSize]=useState<FrameSize>(nominal)
  const [chosen,setChosen]=useState<number>(-1)
  const [session]=useState(controllerSession)
  const pageUrl=outputUrl(session)
  const display=useRef<ScreensInfo|null>(null)
  const outputRef=useRef<Output|null>(null)
  const chan=useRef<Connection|null>(null)
  const watch=useRef<(()=>void)|undefined>(undefined)
  const layout=useRef<Layout|null>(null)
  const metrics=useRef({max:0,line:100,page:600})
  const rev=useRef(0)
  const bodyCount=useRef({text:'',units:0})
  const motion=useRef<Motion>(idle())
  const [sample,setSample]=useState(()=>readMotion(motion.current,0))
  const [tail,setTail]=useState(0)
  const [black,setBlack]=useState(false)
  const schedule=useRef(0)
  const launchTimer=useRef(0)
  const controlled=useRef(false)

  function active(w=library.current){return w?.scripts.find(s=>s.id===w.selected)}
  function currentAnchor(){
    return renderer.current?.anchorAt(readMotion(motion.current,metrics.current.max).position)??originAnchor()
  }
  function displayedPosition(next:Motion){
    motion.current=next
    renderer.current?.setMotion(next)
    setSample(readMotion(next,metrics.current.max))
    setBlack(next.black)
  }
  function transmitMotion(next:Motion){
    displayedPosition(next)
    if(outputRef.current&&layout.current)chan.current?.send({type:'motion',revision:rev.current,motion:next})
  }
  function update(next:Workspace,dirty=true){
    library.current=next
    setWorkspace(next)
    if(dirty)queueSave()
  }
  function queueSave(){
    if(!controlled.current||schedule.current)return
    setSaving('正在保存…')
    schedule.current=window.setTimeout(()=>{
      schedule.current=0
      const snapshot=library.current
      if(!snapshot||!controlled.current)return
      void saveWorkspace(snapshot).then(()=>setSaving('已保存在本机'),error=>{
        setSaving('保存失败')
        setStatus('浏览器未能写入工作区。请用「备份」保存当前内容。'+(error instanceof Error?' '+error.message:''))
      })
    },320)
  }
  function checkpoint(){
    const w=library.current, script=active(w)
    if(!w||!script||layout.current?.text!==script.live)return
    const point=currentAnchor()
    if(script.position.offset===point.offset&&Math.abs(script.position.fraction-point.fraction)<.035)return
    update({...w,scripts:w.scripts.map(item=>item.id===script.id?{...item,position:point}:item)})
  }

  function applyLayout(point:Anchor,reset=false,size=outputRef.current?.size??outputSize){
    const w=library.current, view=renderer.current
    if(!w||!view)return
    const previous=motion.current, previousMax=metrics.current.max, time=now()
    const script=active(w), text=script?.live??''
    if(text!==bodyCount.current.text)bodyCount.current={text,units:countUnits(text)}
    const packet:Layout={...size,text,style:w.style,anchor:point,straight:false}
    const shape=view.layout({...packet,straight:w.straightPreview})
    layout.current=packet
    const version=++rev.current
    setOutputSize(size)
    metrics.current=shape
    setTail(shape.max)
    const next=rebase(previous,previousMax,{
      offset:shape.position,rate:speedFor(w,bodyCount.current.units,shape.max),
      ...(reset||!text.trim()?{spent:0,running:false,at:time}:{}),
    },time)
    displayedPosition(next)
    if(outputRef.current)chan.current?.send({type:'layout',revision:version,layout:packet,motion:next})
  }

  function pauseAt(position?:number,blank=motion.current.black){
    const time=now()
    transmitMotion(rebase(motion.current,metrics.current.max,{running:false,black:blank,at:time,
      ...(position===undefined?{}:{offset:clamp(position,0,metrics.current.max)})},time))
    checkpoint()
  }

  function setConnection(value:Output|null){outputRef.current=value;setOutput(value)}
  function lostOutput(text='输出已断开。已暂停，可重新打开输出窗口。'){
    if(!outputRef.current)return
    pauseAt();setConnection(null);setStatus(text)
    watch.current?.();watch.current=undefined
  }
  function receive(message:Parameters<Parameters<typeof connect>[2]>[0]){
    if(!controlled.current)return
    if(message.type==='hello'){
      const connected=outputRef.current
      if(connected&&connected.peer!==message.peer)return
      clearTimeout(launchTimer.current)
      setPendingOutput(false)
      const size=validSize(message.size)
      if(!connected){
        const point=currentAnchor()
        pauseAt(undefined,false)
        setConnection({peer:message.peer,size,fullscreen:message.fullscreen})
        watch.current?.();watch.current=afterPeerLeaves(session,'output',()=>lostOutput())
        applyLayout(point,false,size)
        setStatus(message.fullscreen?'已连接全屏输出。':'已连接输出窗口。可将它拖到扩展屏后点击全屏。')
      }else if(layout.current){
        chan.current?.send({type:'layout',revision:rev.current,layout:layout.current,motion:motion.current})
      }
      return
    }
    const connected=outputRef.current
    if(!connected||connected.peer!==message.peer)return
    if(message.type==='output-left'){
      pauseAt(message.position);lostOutput();return
    }
    if(message.type==='output-hold'){
      pauseAt(message.position);setStatus('输出已返回窗口，播放暂停。');return
    }
    if(message.type==='viewport'){
      const size=validSize(message.size)
      const point=currentAnchor()
      const exiting=connected.fullscreen&&!message.fullscreen
      if(exiting)pauseAt()
      setConnection({peer:connected.peer,size,fullscreen:message.fullscreen})
      if(size.width!==connected.size.width||size.height!==connected.size.height)applyLayout(point,false,size)
      if(exiting)setStatus('已退出全屏，播放暂停。')
      else if(message.fullscreen)setStatus('扩展屏已全屏。')
    }
    if(message.type==='rendered'&&message.revision===rev.current&&Number.isFinite(message.max)&&message.max>=0&&Math.abs(message.max-metrics.current.max)>1){
      const old=metrics.current.max
      metrics.current={...metrics.current,max:message.max}
      setTail(message.max)
      const w=library.current
      if(w)transmitMotion(rebase(motion.current,old,{rate:speedFor(w,bodyCount.current.units,message.max)}))
    }
  }
  const receiveRef=useRef(receive)
  receiveRef.current=receive

  useEffect(()=>{
    if(!preview.current)return
    const stage=createStage(preview.current)
    renderer.current=stage
    let closed=false, releaseLibrary:(()=>void)|undefined, releaseSession:(()=>void)|undefined
    async function boot(){
      try{
        const free=await acquire('teleprompter-workspace-v1')
        if(closed){free?.();return}
        if(!free){setStatus('另一个网页已占用主控。关闭旧主控后，刷新此页。');return}
        releaseLibrary=free
        const sessionFree=await sessionLease(session,'control')
        if(closed){sessionFree?.();return}
        if(!sessionFree){setStatus('已有主控正在运行，关闭旧窗口后再刷新。');return}
        releaseSession=sessionFree
        controlled.current=true
        setOwnWorkspace(true)
        chan.current=connect(session,'control',message=>receiveRef.current(message))
        try{
          const result=await loadWorkspace()
          if(closed)return
          update(result.workspace,false);applyLayout(active(result.workspace)?.position??originAnchor(),true,nominal)
          setStatus(result.recovered?'已从上一份有效记录恢复，播放保持暂停。':'工作区已就绪。')
        }catch(error){if(!closed)setStatus(error instanceof Error?error.message:'无法读取工作区。')}
        chan.current?.send({type:'alive'})
      }catch(error){if(!closed)setStatus(error instanceof Error?error.message:'无法启动网页提词器。')}
    }
    void boot()
    let tick=0
    const timer=window.setInterval(()=>{
      const frame=motion.current
      if(!frame.running)return
      const reading=readMotion(frame,metrics.current.max)
      setSample(reading)
      if(reading.ended){transmitMotion(rebase(frame,metrics.current.max,{running:false,at:now()}));checkpoint();tick=0}
      else if(++tick>=12){checkpoint();tick=0}
    },160)
    const onHide=()=>{
      if(!controlled.current)return
      pauseAt()
      chan.current?.send({type:'suspend'})
      chan.current?.close()
      watch.current?.()
      releaseSession?.();releaseLibrary?.()
      controlled.current=false
      const snapshot=library.current
      if(snapshot)void saveWorkspace(snapshot).catch(()=>{})
    }
    const onShow=(event:PageTransitionEvent)=>{if(event.persisted)location.reload()}
    window.addEventListener('pagehide',onHide)
    window.addEventListener('pageshow',onShow)
    return ()=>{
      closed=true;onHide();clearInterval(timer);clearTimeout(launchTimer.current);clearTimeout(schedule.current)
      window.removeEventListener('pagehide',onHide);window.removeEventListener('pageshow',onShow)
      stage.dispose();renderer.current=null
      display.current?.removeEventListener('screenschange',screenChangedRef.current)
    }
    // The session, element and browser resource lifetimes are bound to this mounted controller.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  },[session])

  function screenChanged(){
    const details=display.current
    if(!details)return
    setScreens([...details.screens])
    setChosen(details.screens.indexOf(details.screens.find(screen=>!screen.isPrimary)??details.screens[0]))
    if(outputRef.current){pauseAt();setStatus('显示器连接情况已变化。检查输出屏后再播放。')}
  }
  const screenChangedRef=useRef(screenChanged)
  async function discover(){
    if(!webWindow.getScreenDetails){setStatus('此浏览器使用手动定位。打开输出后，将窗口拖到扩展屏。');return}
    try{
      const details=await webWindow.getScreenDetails()
      display.current?.removeEventListener('screenschange',screenChangedRef.current)
      display.current=details
      details.addEventListener('screenschange',screenChangedRef.current)
      screenChangedRef.current()
      if(details.screens.length<2)setStatus('只识别到一块显示器。请在系统中启用扩展桌面。')
      else setStatus('已获得显示器列表，可以选择输出位置。')
    }catch{setStatus('未获得显示器权限。仍可手动拖动输出窗口到扩展屏。')}
  }

  function openOutput(){
    if(!controlled.current||!library.current)return
    if(outputRef.current){setStatus('此会话已有输出窗口。可通过「退出输出」解除连接。');return}
    pauseAt(undefined,false)
    const screen=screens[chosen]
    const placement=screen?('left='+(screen.availLeft+12)+',top='+(screen.availTop+12)+',width='+Math.max(420,screen.availWidth-40)+',height='+Math.max(360,screen.availHeight-60)):'width=900,height=640'
    const windowOutput=window.open(pageUrl,'teleprompter-'+session,'popup,'+placement)
    if(!windowOutput){setPendingOutput(true);setStatus('弹窗被拦截。请在新窗口手动打开输出链接。');return}
    setPendingOutput(true)
    clearTimeout(launchTimer.current)
    launchTimer.current=window.setTimeout(()=>{if(!outputRef.current)setStatus('等待输出窗口连接。也可在同一浏览器中手动打开输出链接。')},2200)
    setStatus('等待输出窗口连接…')
  }
  function closeOutput(){
    if(!outputRef.current){setPendingOutput(false);pauseAt();return}
    pauseAt(undefined,true)
    chan.current?.send({type:'leave',motion:motion.current})
    lostOutput('已退出输出，阅读位置已保留。')
    pauseAt(undefined,false)
  }

  function change(patch:Partial<Workspace>,kind:'none'|'layout'|'speed'|'manual'='none'){
    const w=library.current
    if(!w||!controlled.current)return
    if(Object.entries(patch).every(([key,value])=>w[key as keyof Workspace]===value))return
    const anchor=currentAnchor()
    update({...w,...patch})
    if(kind==='layout')applyLayout(anchor)
    else if(kind==='manual'){
      pauseAt();transmitMotion({...motion.current,rate:speedFor(library.current!,bodyCount.current.units,metrics.current.max)})
    }
    else if(kind==='speed')transmitMotion(rebase(motion.current,metrics.current.max,{rate:speedFor(library.current!,bodyCount.current.units,metrics.current.max)}))
  }
  function replaceWorkspace(w:Workspace){
    if(!controlled.current)return
    pauseAt(undefined,false)
    update(w)
    applyLayout(active(w)?.position??originAnchor(),true)
  }
  function select(id:string|null,confirming=true){
    const w=library.current
    if(!w||w.selected===id)return
    const script=w.scripts.find(s=>s.id===id)
    if(confirming&&outputRef.current&&!window.confirm('切换到「'+(script?.title??'空稿')+'」并保持暂停？'))return
    pauseAt(undefined,false)
    update({...library.current!,selected:id})
    applyLayout(script?.position??originAnchor(),true)
  }
  function editScript(id:string,fn:(script:Script)=>Script){
    const w=library.current
    if(w)change({scripts:w.scripts.map(s=>s.id===id?fn(s):s)})
  }
  function commitDraft(){
    const w=library.current,script=active(w)
    if(!w||!script)return
    const anchor=currentAnchor(), adjusted=moveMarkers(script.live,script.draft,[{name:'',offset:anchor.offset}])[0]
    const position={offset:adjusted.offset,fraction:anchor.fraction}
    editScript(script.id,s=>({...s,live:s.draft,liveMarkers:s.markers.map(m=>({...m})),position}))
    applyLayout(position)
    setStatus('正文和标记已应用。')
  }
  function seek(position:number){
    const next=rebase(motion.current,metrics.current.max,{offset:clamp(position,0,metrics.current.max),at:now()})
    transmitMotion(next);checkpoint()
  }
  function goToAnchor(anchor:Anchor){seek(renderer.current?.positionFor(anchor)??0)}
  function statusText(value:string){setStatus(value)}
  function command(action:KeyAction){
    const w=library.current,view=renderer.current
    if(!controlled.current||!w||!view)return
    const snapshot=readMotion(motion.current,metrics.current.max)
    switch(action){
      case 'play':{
        if(motion.current.black||!active(w)?.live.trim())return
        if(motion.current.running&&!snapshot.ended){pauseAt();return}
        const restart=snapshot.position>=metrics.current.max
        transmitMotion({...motion.current,offset:restart?0:snapshot.position,spent:restart?0:snapshot.elapsed,
          at:now()+w.countdown*1000,running:true})
        break
      }
      case 'black':pauseAt(undefined,!motion.current.black);break
      case 'escape':closeOutput();break
      case 'slower':case 'faster':{
        const sign=action==='faster'?1:-1
        if(w.useWordsPerMinute)change({wordsPerMinute:clamp(w.wordsPerMinute+sign*10,30,900)},'speed')
        else change({speed:clamp(w.speed+sign*8,10,480)},'speed')
        break
      }
      case 'start':seek(0);break
      case 'end':seek(metrics.current.max);break
      case 'up':seek(view.step(snapshot.position,-1));break
      case 'down':seek(view.step(snapshot.position,1));break
      case 'pageUp':seek(snapshot.position-metrics.current.page);break
      case 'pageDown':seek(snapshot.position+metrics.current.page);break
      case 'cue-prev':case 'cue-next':{
        const script=active(w)
        if(!script)return
        const choices=landmarks(script).map(m=>view.positionFor({offset:m.offset,fraction:0})).sort((a,b)=>a-b)
        const pos=action==='cue-next'?choices.find(p=>p>snapshot.position+1):choices.findLast(p=>p<snapshot.position-1)
        if(pos!==undefined)seek(pos)
        break
      }
    }
  }
  const remaining=workspace?.manual||motion.current.rate<=0?null:Math.max(0,(metrics.current.max-sample.position)/motion.current.rate)
  return {preview,workspace,script:active(workspace),status,saving,output,pendingOutput,pageUrl,ownWorkspace,screens,chosen,setChosen,
    sample,tail,black,remaining,discover,openOutput,closeOutput,change,replaceWorkspace,select,editScript,commitDraft,seek,goToAnchor,
    command,setStatus:statusText}
}

function validSize(size:FrameSize):FrameSize{
  return {width:clamp(Number(size.width)||nominal.width,160,16384),height:clamp(Number(size.height)||nominal.height,120,16384)}
}
export function landmarks(script:Script){
  const parts:{name:string;offset:number;marker?:boolean}[]=[]
  let offset=0
  for(const [index,line] of script.live.split('\n').entries()){
    if(line.trim())parts.push({name:(index+1)+' · '+line.trim().slice(0,56),offset})
    offset+=line.length+1
  }
  parts.push(...script.liveMarkers.map(m=>({...m,marker:true})))
  return parts.sort((a,b)=>a.offset-b.offset)
}
export type Prompter=ReturnType<typeof usePrompter>
