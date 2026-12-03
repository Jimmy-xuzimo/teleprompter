import {useEffect,useRef,type ReactNode} from 'react'

export function Modal({title,close,children}:{title:string;close:()=>void;children:ReactNode}){
  const ref=useRef<HTMLDialogElement>(null)
  useEffect(()=>{
    const dialog=ref.current
    dialog?.showModal()
    return ()=>dialog?.close()
  },[])
  return <dialog ref={ref} className="dialog" onCancel={event=>{event.preventDefault();close()}}>
    <div className="dialog-head"><h2>{title}</h2><button className="icon-btn" aria-label="关闭对话框" onClick={close}>×</button></div>
    <div className="dialog-body">{children}</div>
  </dialog>
}
