import {clamp} from './model.ts'

export type Motion = {offset:number;at:number;spent:number;rate:number;running:boolean;black:boolean}
export const now = () => performance.timeOrigin + performance.now()
export const idle = (): Motion => ({offset:0,at:now(),spent:0,rate:0,running:false,black:false})

export function readMotion(f:Motion,tail:number,time=now()){
  const seconds = Math.max(0,(time-f.at)/1000)
  const maxSeconds=f.rate>0 ? Math.max(0,tail-f.offset)/f.rate : Infinity
  const passed=f.running ? Math.min(seconds,maxSeconds) : 0
  const countdown=f.running && time<f.at ? Math.ceil((f.at-time)/1000) : 0
  const position=clamp(f.offset+passed*f.rate,0,tail)
  return {position, elapsed:f.spent+passed, countdown, rolling:f.running&&!countdown&&seconds<maxSeconds,
    ended:f.running&&!countdown&&seconds>=maxSeconds}
}
export function rebase(frame:Motion,max:number,patch:Partial<Motion>,time=now()):Motion{
  const sample=readMotion(frame,max,time)
  return {...frame,offset:sample.position,spent:sample.elapsed,at:sample.countdown?frame.at:time,
    running:frame.running&&!sample.ended,...patch}
}
