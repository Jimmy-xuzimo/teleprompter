import {FILE_LIMIT} from './model.ts'

export async function importText(file:File,legacy:boolean){
  if(file.size>FILE_LIMIT)throw Error('文件不能超过 50 MB。')
  const content=await file.arrayBuffer()
  const worker=new Worker(new URL('./import.worker.ts',import.meta.url),{type:'module'})
  try{
    return await new Promise<string>((resolve,reject)=>{
      const timeout=window.setTimeout(()=>reject(Error('导入超时，请拆分文件后再试。')),15_000)
      worker.onmessage=(event:MessageEvent<{text?:string;error?:string}>)=>{
        clearTimeout(timeout)
        if(typeof event.data.text==='string')resolve(event.data.text)
        else reject(Error(event.data.error || '导入失败。'))
      }
      worker.onerror=()=>{clearTimeout(timeout);reject(Error('无法启动稿件解析组件。'))}
      worker.postMessage({name:file.name,content,legacy},[content])
    })
  }finally{worker.terminate()}
}

export function download(name:string,body:string,mime:string){
  const url=URL.createObjectURL(new Blob([body],{type:mime}))
  const link=document.createElement('a')
  link.href=url;link.download=name
  link.click()
  window.setTimeout(()=>URL.revokeObjectURL(url),10_000)
}
