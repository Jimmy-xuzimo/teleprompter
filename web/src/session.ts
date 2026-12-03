import type {Motion} from './clock.ts'
import type {FrameSize,Layout} from './renderer/stage.ts'
import {outputPage} from './paths.ts'

type ControlMessage =
 | {type:'layout';revision:number;layout:Layout;motion:Motion}
 | {type:'motion';revision:number;motion:Motion}
 | {type:'leave';motion:Motion}
 | {type:'suspend'}
 | {type:'alive'}
type OutputMessage =
 | {type:'hello';size:FrameSize;fullscreen:boolean}
 | {type:'viewport';size:FrameSize;fullscreen:boolean}
 | {type:'output-hold';position:number}
 | {type:'output-left';position:number}
 | {type:'rendered';revision:number;max:number}
export type Payload=ControlMessage|OutputMessage
export type Peer='control'|'output'
type Envelope=Payload & {protocol:1;side:Peer;peer:string}

export function connect(session:string,side:Peer,onMessage:(message:Envelope)=>void){
  const channel=new BroadcastChannel('teleprompter-v1:'+session)
  const peer=crypto.randomUUID()
  channel.onmessage=(event:MessageEvent<Envelope>)=>{
    const data=event.data
    if(data?.protocol===1&&data.side===(side==='control'?'output':'control')&&typeof data.peer==='string')onMessage(data)
  }
  let closed=false
  return {
    send(payload:Payload){if(!closed)channel.postMessage({...payload,protocol:1,side,peer})},
    close(){if(!closed){closed=true;channel.close()}},
  }
}
export type Connection=ReturnType<typeof connect>

const leaseName=(session:string,peer:Peer)=>'teleprompter-v1:'+session+':'+peer
export function acquire(name:string):Promise<(()=>void)|null>{
  return new Promise((resolve,reject)=>{
    if(!navigator.locks){reject(Error('此浏览器缺少本机窗口协调功能，请更新浏览器。'));return}
    navigator.locks.request(name,{ifAvailable:true},async(lock)=>{
      if(!lock){resolve(null);return}
      await new Promise<void>(release=>resolve(release))
    }).catch(reject)
  })
}
export const sessionLease=(session:string,peer:Peer)=>acquire(leaseName(session,peer))
export function afterPeerLeaves(session:string,peer:Peer,run:()=>void){
  const controller=new AbortController()
  // The paired page already holds this lock. The callback runs once that page releases it.
  navigator.locks.request(leaseName(session,peer),{signal:controller.signal},()=>{
    if(!controller.signal.aborted)run()
  }).catch(error=>{
    if(error?.name!=='AbortError')console.warn('Window ownership check unavailable.',error)
  })
  return ()=>controller.abort()
}
export function controllerSession(){
  if(/^[a-f\d-]{36}$/i.test(sessionStorage.getItem('teleprompter-session')??''))return sessionStorage.getItem('teleprompter-session')!
  const id=crypto.randomUUID()
  sessionStorage.setItem('teleprompter-session',id)
  return id
}
export const readOutputSession=()=>{
  const id=new URLSearchParams(location.hash.slice(1)).get('s')??''
  return /^[a-f\d]{8}-[a-f\d]{4}-[a-f\d]{4}-[a-f\d]{4}-[a-f\d]{12}$/i.test(id)?id:null
}
export const outputUrl=(session:string)=>new URL('#s='+session,outputPage).href

export interface OutputScreen extends Screen {label:string;isPrimary:boolean;left:number;top:number;availLeft:number;availTop:number}
export interface ScreensInfo extends EventTarget {screens:OutputScreen[];currentScreen:OutputScreen}
type WindowExtensions=Window&{
  getScreenDetails?:()=>Promise<ScreensInfo>
  queryLocalFonts?:()=>Promise<Array<{family:string}>>
}
export const webWindow=window as WindowExtensions
