import {makeWorkspace,parseWorkspace,type Workspace} from './model.ts'

let opening: Promise<IDBDatabase>|undefined
function database(){
  if(opening)return opening
  opening=new Promise<IDBDatabase>((resolve,reject)=>{
    const request=indexedDB.open('teleprompter-workspace',1)
    request.onupgradeneeded=()=>request.result.createObjectStore('data')
    request.onsuccess=()=>resolve(request.result)
    request.onerror=()=>reject(request.error)
    request.onblocked=()=>reject(Error('浏览器正在等待关闭旧版提词器窗口。'))
  })
  opening.catch(()=>{opening=undefined})
  return opening
}

export async function loadWorkspace():Promise<{workspace:Workspace; recovered:boolean}>{
  const db=await database()
  const store=db.transaction('data').objectStore('data')
  const result=await new Promise<unknown[]>((resolve,reject)=>{
    const a=store.get('current'), b=store.get('previous')
    store.transaction.oncomplete=()=>resolve([a.result,b.result])
    store.transaction.onabort=()=>reject(store.transaction.error)
  })
  if(result.every(v=>v===undefined))return {workspace:makeWorkspace(),recovered:false}
  for(let i=0;i<result.length;i++){
    try{return {workspace:parseWorkspace(result[i]),recovered:i>0}}catch{/* try previous */}
  }
  throw Error('工作区和上次备份均无法读取，请选择有效的工作区备份。')
}

export async function saveWorkspace(workspace:Workspace){
  const db=await database()
  await new Promise<void>((resolve,reject)=>{
    const tx=db.transaction('data','readwrite')
    const store=tx.objectStore('data')
    const request=store.get('current')
    request.onsuccess=()=>{
      if(request.result!==undefined){
        try{parseWorkspace(request.result);store.put(request.result,'previous')}catch{/* retain last known good data */}
      }
      store.put(workspace,'current')
    }
    tx.oncomplete=()=>resolve()
    tx.onabort=()=>reject(tx.error ?? Error('浏览器未能保存稿件。'))
  })
}
