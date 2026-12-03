import {readMotion,idle,type Motion} from '../clock.ts'
import {clamp,type Anchor,type Style} from '../model.ts'
import './stage.css'

export type FrameSize={width:number;height:number}
export type Layout=FrameSize & {text:string;style:Style;anchor:Anchor;straight:boolean}
const px=(n:number)=>n+'px'

function lastAtOrBefore(list:number[],value:number){
  let low=0,high=list.length
  while(low<high){
    const middle=(low+high)>>>1
    if(list[middle]<=value+.02) low=middle+1
    else high=middle
  }
  return Math.max(0,low-1)
}

/** Layout and reading anchors follow the Windows renderer, adapted to a browser host element. */
export function createStage(host:HTMLElement){
  host.dataset.stage=''
  host.innerHTML='<div class="surface-frame"><div class="reading-surface"><div class="stage-clip"><div class="stage-text"></div></div><div class="stage-highlight"></div><div class="stage-dim-top"></div><div class="stage-dim-bottom"></div><div class="stage-guide"><i></i><i></i></div></div><div class="stage-countdown" hidden></div><div class="stage-black" hidden></div></div>'
  const node=(c:string)=>host.querySelector<HTMLElement>('.'+c)!
  const frame=node('surface-frame'), surface=node('reading-surface'), text=node('stage-text')
  const cover=node('stage-black'), countdown=node('stage-countdown'), clip=node('stage-clip')
  const highlight=node('stage-highlight'), dimTop=node('stage-dim-top'),dimBottom=node('stage-dim-bottom'),guide=node('stage-guide')
  const range=document.createRange()
  let current:Layout|undefined, currentText:string|undefined
  let offsets:number[]=[], tops:number[]=[], blocks:HTMLElement[]=[]
  let line=1, max=0, page=1, scale=1, flipY=false, raf=0, motion=idle()

  function fit(){
    if(!current)return
    scale=Math.min(host.clientWidth/current.width,host.clientHeight/current.height)||1
    frame.style.transform='translate(-50%, -50%) scale('+scale+')'
  }
  const observer=new ResizeObserver(fit)
  observer.observe(host)

  function glyphIndex(text:Text|null,index:number){
    if(!text?.length)return 0
    const i=clamp(index,0,text.length-1), unit=text.data.charCodeAt(i)
    return i>0&&unit>=0xdc00&&unit<=0xdfff?i-1:i
  }
  function glyphTop(block:HTMLElement,index:number){
    const node=block.firstChild as Text|null
    if(!node?.length)return block.offsetTop
    const i=glyphIndex(node,index)
    range.setStart(node,i)
    range.setEnd(node,i+(node.data.codePointAt(i)!>0xffff?2:1))
    const rect=range.getBoundingClientRect(), parent=block.getBoundingClientRect()
    const deviation=flipY?parent.bottom-rect.bottom:rect.top-parent.top
    const top=Math.max(0,Math.round((deviation/scale-(line-rect.height/scale)/2)/line)*line)
    return block.offsetTop+top
  }
  function positionFor(anchor:Anchor){
    const index=lastAtOrBefore(offsets,anchor.offset), block=blocks[index]
    return block?clamp(glyphTop(block,anchor.offset-offsets[index])+anchor.fraction*line,0,max):0
  }
  function anchorAt(value:number):Anchor{
    const pos=clamp(value,0,max)
    const index=lastAtOrBefore(tops,pos),block=blocks[index]
    if(!block)return {offset:0,fraction:0}
    const el=block.firstChild as Text|null
    let low=0,high=el?.length??0
    while(low<high){
      const middle=(low+high)>>>1
      if(glyphTop(block,middle)+line<=pos+.5)low=middle+1
      else high=middle
    }
    const place=glyphIndex(el,low)
    return {offset:offsets[index]+place,fraction:clamp((pos-glyphTop(block,place))/line,0,.99)}
  }
  function step(pos:number,direction:number){
    const index=lastAtOrBefore(tops,pos),block=blocks[index]
    if(!block)return 0
    const start=tops[index],last=glyphTop(block,block.textContent!.length-1)
    const startLine=start+Math.floor(Math.max(0,pos-start+.5)/line)*line
    if(direction>0)return clamp(startLine+line<=last+1?startLine+line:tops[index+1]??max,0,max)
    if(pos>last+line)return last
    if(startLine>start+1)return startLine-line
    const previous=blocks[index-1]
    return previous?glyphTop(previous,previous.textContent!.length-1):0
  }

  function paint(){
    raf=0
    const result=readMotion(motion,max)
    text.style.transform='translate3d(0,'+px(-result.position)+',0)'
    cover.hidden=!motion.black
    countdown.hidden=!result.countdown
    const label=String(result.countdown)
    if(countdown.textContent!==label)countdown.textContent=label
    if(motion.running&&!result.ended)raf=requestAnimationFrame(paint)
  }
  function stopFrame(){ if(raf){cancelAnimationFrame(raf);raf=0} }
  function setMotion(next:Motion){motion=next;stopFrame();paint()}

  function layout(next:Layout){
    stopFrame()
    current=next
    const {style:a,width,height}=next
    frame.style.width=px(width);frame.style.height=px(height);fit()
    flipY=a.mirrorY&&!next.straight
    const mirror='scale('+(a.mirrorX&&!next.straight?-1:1)+','+(flipY?-1:1)+')'
    surface.style.transform=mirror
    countdown.style.transform=mirror
    countdown.style.fontSize=px(Math.min(height*.19,width*.30))
    surface.style.background=a.background
    const top=height*a.top/100,bottom=height*a.bottom/100,usable=height-top-bottom
    const left=width*a.left/100,right=width*a.right/100
    const readWidth=(width-left-right)*a.width/100, side=(width-left-right-readWidth)/2
    Object.assign(clip.style,{top:px(top),bottom:px(bottom),left:px(left+side),right:px(right+side)})
    line=a.size*a.line
    const y=usable*a.guidePosition/100
    const focus=Math.min(usable*a.focusHeight/200,y,usable-y)
    const reference=top+y
    Object.assign(text.style,{top:px(y-line/2),color:a.foreground,fontFamily:'"'+a.font.replace(/["\\\x00-\x1f]/g,'')+'", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Segoe UI", sans-serif',
      fontSize:px(a.size),fontWeight:a.weight,lineHeight:px(line),letterSpacing:px(a.letter),textAlign:a.align})
    text.style.setProperty('--paragraph',px(a.paragraph))
    if(currentText!==next.text){
      currentText=next.text
      const fragment=document.createDocumentFragment()
      offsets=[];let offset=0
      blocks=next.text.split('\n').map(value=>{
        const block=document.createElement('p')
        block.textContent=value
        offsets.push(offset)
        offset+=value.length+1
        fragment.append(block)
        return block
      })
      text.replaceChildren(fragment)
    }
    guide.hidden=!a.guide
    Object.assign(guide.style,{top:px(reference),left:px(left+side/2),right:px(right+side/2),opacity:String(a.guideOpacity/100)})
    guide.style.setProperty('--guide-color',a.guideColor)
    highlight.hidden=!a.highlight
    Object.assign(highlight.style,{top:px(reference-focus),height:px(focus*2),background:a.guideColor,opacity:String(a.highlightOpacity/100)})
    dimTop.hidden=dimBottom.hidden=!a.dim
    Object.assign(dimTop.style,{height:px(reference-focus),background:a.background,opacity:String(a.dimOpacity/100)})
    Object.assign(dimBottom.style,{top:px(reference+focus),background:a.background,opacity:String(a.dimOpacity/100)})
    tops=blocks.map(block=>block.offsetTop)
    const tail=blocks.at(-1)
    max=next.text.trim()&&tail?Math.max(0,tail.offsetTop+tail.offsetHeight-line):0
    page=Math.max(line,usable-line)
    return {max,page,line,position:positionFor(next.anchor)}
  }
  return {layout,setMotion,anchorAt,positionFor,step,dispose(){
    observer.disconnect();stopFrame();host.replaceChildren()
  }}
}
export type Stage=ReturnType<typeof createStage>
