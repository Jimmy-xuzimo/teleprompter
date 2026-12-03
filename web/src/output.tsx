import {useEffect,useRef,useState} from 'react'
import {idle,now,rebase,readMotion,type Motion} from './clock.ts'
import {createStage} from './renderer/stage.ts'
import {afterPeerLeaves,connect,readOutputSession,sessionLease,type Connection} from './session.ts'
import {applicationBase} from './paths.ts'

export function Output(){
  const host=useRef<HTMLDivElement>(null)
  const [status,setStatus]=useState('正在连接主控…')
  const [paired,setPaired]=useState(false)
  const [fullscreen,setFullscreen]=useState(false)
  const [hint,setHint]=useState('')
  const [clean,setClean]=useState(false)
  const hold=useRef<()=>void>(()=>{})
  const pairing=readOutputSession()

  useEffect(()=>{
    if(!pairing||!host.current)return
    const painter=host.current, stage=createStage(painter)
    let channel:Connection|undefined, release:(()=>void)|undefined, stopWatch:(()=>void)|undefined
    let disposed=false, controller:string|undefined, revision=-1, max=0, motion=idle()
    let viewportTimer=0, helloTimer=0
    const frame=()=>({width:Math.max(1,painter.clientWidth),height:Math.max(1,painter.clientHeight)})
    const handshake=()=>channel?.send({type:'hello',size:frame(),fullscreen:!!document.fullscreenElement})
    const freeze=(blank=false)=> {
      motion=rebase(motion,max,{running:false,black:blank||motion.black,at:now()})
      stage.setMotion(motion)
    }
    const loseController=()=>{
      controller=undefined;revision=-1;freeze(true)
      setPaired(false);setStatus('主控已关闭或刷新，画面已暂停。等待重新连接。')
    }
    const publishViewport=()=> {
      if(!controller){handshake();return}
      channel?.send({type:'viewport',size:frame(),fullscreen:!!document.fullscreenElement})
    }
    const onResize=()=>{
      clearTimeout(viewportTimer)
      viewportTimer=window.setTimeout(publishViewport,100)
    }
    const geometry=new ResizeObserver(onResize)
    geometry.observe(painter)
    let hadFullscreen=!!document.fullscreenElement
    const onFullscreen=()=>{
      const active=!!document.fullscreenElement
      if(hadFullscreen&&!active)freeze()
      hadFullscreen=active
      setFullscreen(active)
      publishViewport()
    }
    const onHide=()=>{
      if(!controller)return
      freeze()
      channel?.send({type:'output-left',position:readMotion(motion,max).position})
    }
    hold.current=()=>{
      freeze()
      channel?.send({type:'output-hold',position:readMotion(motion,max).position})
    }
    const onShow=(event:PageTransitionEvent)=>{if(event.persisted)location.reload()}

    async function start(){
      try{
        const unlock=await sessionLease(pairing!,'output')
        if(disposed){unlock?.();return}
        if(!unlock){setStatus('这个会话已有一个输出窗口。关闭原窗口后刷新此页。');return}
        release=unlock
        channel=connect(pairing!,'output',message=>{
          if(message.type==='layout'){
            if(controller&&controller!==message.peer)return
            if(message.revision<revision)return
            const initial=!controller
            controller=message.peer;revision=message.revision
            const shape=stage.layout(message.layout)
            max=shape.max
            motion=message.motion
            stage.setMotion(motion)
            channel?.send({type:'rendered',revision,max})
            setPaired(true);setStatus('')
            if(initial){stopWatch?.();stopWatch=afterPeerLeaves(pairing!,'control',loseController)}
          }else if(message.type==='motion'&&message.peer===controller&&message.revision===revision){
            motion=message.motion;stage.setMotion(motion)
          }else if(message.type==='suspend'&&message.peer===controller){
            stopWatch?.();loseController()
          }else if(message.type==='leave'&&message.peer===controller){
            motion=message.motion;freeze(true)
            setPaired(false);setStatus('输出已停止。可以关闭此窗口。')
            controller=undefined;revision=-1
            if(document.fullscreenElement)void document.exitFullscreen().catch(()=>{})
            // Release this connection before a replacement output opens.
            stopWatch?.();channel?.close();release?.();release=undefined
            clearInterval(helloTimer)
          }else if(message.type==='alive'&&!controller)handshake()
        })
        handshake()
        helloTimer=window.setInterval(()=>{if(!controller)handshake()},500)
      }catch(error){if(!disposed)setStatus(error instanceof Error?error.message:'无法连接主控。')}
    }
    window.addEventListener('resize',onResize)
    document.addEventListener('fullscreenchange',onFullscreen)
    window.addEventListener('pagehide',onHide)
    window.addEventListener('pageshow',onShow)
    void start()
    return ()=>{
      disposed=true;onHide();clearInterval(helloTimer);clearTimeout(viewportTimer);stopWatch?.();channel?.close();release?.()
      window.removeEventListener('resize',onResize);document.removeEventListener('fullscreenchange',onFullscreen)
      window.removeEventListener('pagehide',onHide);window.removeEventListener('pageshow',onShow)
      geometry.disconnect();stage.dispose()
    }
  },[pairing])

  async function enterFullscreen(){
    try{await document.documentElement.requestFullscreen();setHint('')}
    catch{setHint('浏览器拒绝了网页全屏。可切到「纯画面」，再从浏览器菜单进入全屏。')}
  }
  useEffect(()=>{
    if(!clean)return
    const escape=(event:KeyboardEvent)=>{
      if(event.key==='Escape'){hold.current();setClean(false)}
    }
    window.addEventListener('keydown',escape)
    return ()=>window.removeEventListener('keydown',escape)
  },[clean])
  return <main className={'output-page'+(fullscreen?' is-fullscreen':'')+(clean?' is-clean':'')}>
    <div className="live-output" ref={host} aria-label="提词画面"/>
    {!fullscreen&&!clean&&<div className="output-bar">
      <div><strong>扩展屏输出</strong><p>{hint || (paired?'将此窗口拖到扩展屏，点击全屏，然后回主控操作。':pairing?status:'请从主控打开新的输出窗口。')}</p></div>
      <div className="actions">
        {paired&&<button className="accent" onClick={()=>void enterFullscreen()}>全屏</button>}
        {paired&&<button className="secondary" title="隐藏工具栏，按 Esc 返回" onClick={()=>setClean(true)}>纯画面</button>}
        {!pairing&&<a className="secondary" href={applicationBase.href}>打开主控</a>}
      </div>
    </div>}
    {(fullscreen||clean)&&!paired&&<div className="output-lost" role="status">{status}<button onClick={()=>{
      if(fullscreen)void document.exitFullscreen()
      setClean(false)
    }}>返回窗口</button></div>}
  </main>
}
