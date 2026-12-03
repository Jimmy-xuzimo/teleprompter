import assert from 'node:assert/strict'
import test from 'node:test'
import {clamp,countUnits,makeWorkspace,moveMarkers,parseWorkspace,speedFor} from '../src/model.ts'
import {idle,readMotion,rebase} from '../src/clock.ts'

test('mixed word count follows the native implementation',()=>{
  assert.equal(countUnits('你好，Windows 11! 第二行 → 𠀀'),8)
  assert.equal(countUnits('請體驗；stage01 ---'),4)
  const w=makeWorkspace()
  assert.equal(speedFor(w,180,6000),100)
  assert.equal(speedFor({...w,useWordsPerMinute:false},180,6000),64)
  assert.equal(speedFor({...w,manual:true},180,6000),0)
})
test('legacy Windows backup retains native fields and rebinds the display',()=>{
  const dto=makeWorkspace()
  dto.display='old monitor'
  dto.scripts[0].markers=[{name:'Beginning',offset:5}]
  dto.scripts[0].position={offset:7,fraction:.25}
  dto.scripts[0].draft+=' Pending'
  dto.queue=[dto.scripts[0].id,'obsolete']
  dto.presets=[{name:'Soft',style:{...dto.style,mirrorY:true}}]
  dto.keys.play='None:F8'
  const legacy={...dto,version:1} as Partial<typeof dto>
  delete legacy.useWordsPerMinute;delete legacy.wordsPerMinute
  const result=parseWorkspace(legacy)
  assert.deepEqual(result.scripts,dto.scripts)
  assert.deepEqual(result.queue,[dto.scripts[0].id])
  assert.deepEqual(result.presets,dto.presets)
  assert.equal(result.keys.play,'None:F8')
  assert.equal(result.display,null)
  assert.equal(result.wordsPerMinute,180)
  assert.throws(()=>parseWorkspace({...dto,version:2}),/版本/)
  assert.throws(()=>parseWorkspace({...dto,scripts:[dto.scripts[0],dto.scripts[0]]}),/重复/)
})
test('reading markers follow a text edit',()=>{
  assert.deepEqual(moveMarkers('one two three','one new two three',[{name:'two',offset:4}]),[{name:'two',offset:8}])
  assert.deepEqual(moveMarkers('one old three','one NEW three',[{name:'inside',offset:5}]),[{name:'inside',offset:4}])
  assert.equal(clamp(150,18,100),100)
})
test('the receiver computes its own countdown, position, end and freeze from timestamps',()=>{
  const frame={...idle(),running:true,at:3000,rate:64,offset:10}
  assert.equal(readMotion(frame,10000,1000).countdown,2)
  assert.equal(readMotion(frame,10000,3500).position,42)
  const frozen=rebase(frame,10000,{running:false,black:true,at:3500},3500)
  assert.equal(readMotion(frozen,10000,35000).position,42)
  assert.equal(readMotion(frame,100,9000).position,100)
  assert.equal(readMotion(frame,100,9000).ended,true)
  assert.equal(readMotion({...frame,rate:0},100,9000).position,10)
})
