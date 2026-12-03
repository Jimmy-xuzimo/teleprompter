export const TEXT_LIMIT = 300_000
export const FILE_LIMIT = 50 * 1024 * 1024
export const clamp = (n: number, floor: number, ceiling: number) => Math.min(ceiling, Math.max(floor, n))
export const lineEndings = (text: string) => text.replace(/\r\n?/g, '\n')

export const defaultStyle = {
  font:'Microsoft YaHei', size:72, weight:'500', line:1.52, letter:0, paragraph:22,
  align:'left', foreground:'#F8F7F3', background:'#121315', top:5,bottom:5,left:8,right:8,width:90,
  mirrorX:false,mirrorY:false,guide:true,highlight:true,dim:true,
  guidePosition:39,focusHeight:18,guideOpacity:85,highlightOpacity:6,dimOpacity:32,guideColor:'#F4A86A',
}
export type Style = typeof defaultStyle
export type Anchor = {offset: number; fraction: number}
export type Marker = {name: string; offset: number}
export type Script = {id: string; title: string; draft: string; live: string; markers: Marker[]; liveMarkers: Marker[]; position: Anchor}
export type Preset = {name: string; style: Style}
export type Workspace = {
  version: 1; scripts: Script[]; queue: string[]; selected: string | null; style: Style; presets: Preset[];
  keys: Record<string,string>; display: string | null; speed: number; useWordsPerMinute: boolean;
  wordsPerMinute: number; countdown: number; manual: boolean; straightPreview: boolean
}

export const originAnchor = (): Anchor => ({offset:0,fraction:0})
export const makeScript = (title: string, text = ''): Script =>
  ({id:crypto.randomUUID(),title,draft:text,live:text,markers:[],liveMarkers:[],position:originAnchor()})

export function makeWorkspace(): Workspace {
  const source = '欢迎使用扩展屏提词器。\n\n打开输出窗口，将它拖到扩展屏，再点全屏。回到主控后，空格播放，方向键可逐行移动或调节字速。\n\n可在右侧调整字号、行距、字距和镜像，预览会保持同一阅读位置。\n\nThe quick brown fox jumps over the lazy dog.\n0123456789　→　←'
  const sample = makeScript('扩展屏排练示例', source)
  return {version:1,scripts:[sample],queue:[],selected:sample.id,style:{...defaultStyle},presets:[],keys:{},display:null,
    speed:64,useWordsPerMinute:true,wordsPerMinute:180,countdown:3,manual:false,straightPreview:false}
}

export const formatColor = (s: string) => /^#[0-9a-f]{6}$/i.test(s)
type Obj = Record<string, unknown>
const object = (v: unknown): Obj => {
  if (!v || typeof v !== 'object' || Array.isArray(v)) throw Error('备份数据结构有误。')
  return v as Obj
}
const number = (v: unknown, fallback: number, lo: number, hi: number) =>
  typeof v === 'number' && Number.isFinite(v) ? clamp(v,lo,hi) : fallback
const bool = (v: unknown, fallback: boolean) => typeof v === 'boolean' ? v : fallback
const fallbackString = (v: unknown, fallback: string) => typeof v === 'string' ? v : fallback
const array = (v: unknown): unknown[] => {
  if (!Array.isArray(v)) throw Error('备份数据结构有误。')
  return v
}

export const numericStyle = {
  size:[18,180,1], line:[1,2.8,.05], letter:[-3,18,.5], paragraph:[0,120,1],
  top:[0,25,1], bottom:[0,25,1], left:[0,25,1], right:[0,25,1], width:[35,100,1],
  guidePosition:[10,85,1], focusHeight:[5,40,1],guideOpacity:[0,100,1],highlightOpacity:[0,60,1],dimOpacity:[0,90,1],
} as const
export function sanitizeStyle(value: unknown): Style {
  const data=object(value)
  const style={...defaultStyle}
  for (const key of Object.keys(numericStyle) as (keyof typeof numericStyle)[]) {
    const [lo,hi]=numericStyle[key]
    style[key]=number(data[key],defaultStyle[key],lo,hi)
  }
  for (const key of ['mirrorX','mirrorY','guide','highlight','dim'] as const) style[key]=bool(data[key],defaultStyle[key])
  for (const key of ['foreground','background','guideColor'] as const) {
    if (typeof data[key] === 'string' && formatColor(data[key])) style[key]=data[key]
  }
  const font=fallbackString(data.font,'').trim()
  if (font && font.length<=160) style.font=font
  if (['left','center','right','justify'].includes(String(data.align))) style.align=String(data.align)
  if (['400','500','600','700'].includes(String(data.weight))) style.weight=String(data.weight)
  return style
}

const uuid = /^[\da-f]{8}-[\da-f]{4}-[\da-f]{4}-[\da-f]{4}-[\da-f]{12}$/i
const markerList = (value: unknown,length: number) => array(value).map(raw => {
  const m=object(raw)
  if (typeof m.name!=='string' || typeof m.offset!=='number' || !Number.isSafeInteger(m.offset) || m.offset<0)
    throw Error('备份中的稿件标记有误。')
  return {name:m.name,offset:Math.min(m.offset,length)}
})

export function parseWorkspace(value: unknown): Workspace {
  const dto=object(value)
  if (dto.version!==1) throw Error('这份备份的版本与本应用不兼容。')
  const scripts=array(dto.scripts).map(raw => {
    const s=object(raw)
    if (typeof s.id!=='string'||!uuid.test(s.id)||typeof s.title!=='string'||typeof s.draft!=='string'||typeof s.live!=='string' ||
        s.draft.length>TEXT_LIMIT||s.live.length>TEXT_LIMIT) throw Error('备份中的稿件格式或长度有误。')
    const pos=object(s.position)
    return {id:s.id,title:s.title,draft:s.draft,live:s.live,markers:markerList(s.markers,s.draft.length),
      liveMarkers:markerList(s.liveMarkers,s.live.length),position:{
        offset:Math.round(number(pos.offset,0,0,s.live.length)),fraction:number(pos.fraction,0,0,.99)
      }}
  })
  const ids=new Set(scripts.map(s=>s.id))
  if (ids.size!==scripts.length) throw Error('备份里存在重复稿件。')
  const keys=Object.fromEntries(Object.entries(object(dto.keys)).filter(([key,v]) => Object.hasOwn(keyActions,key)&&typeof v==='string'&&v.length<80)) as Record<string,string>
  const queue=array(dto.queue).filter((id): id is string=>typeof id==='string'&&ids.has(id))
  const presets=array(dto.presets).map(raw => {
    const p=object(raw)
    if (typeof p.name!=='string') throw Error('备份中的排版预设有误。')
    return {name:p.name,style:sanitizeStyle(p.style)}
  })
  return {version:1,scripts,queue,selected:typeof dto.selected==='string'&&ids.has(dto.selected)?dto.selected:scripts[0]?.id??null,
    style:sanitizeStyle(dto.style),presets,keys,display:null,speed:number(dto.speed,64,10,480),
    useWordsPerMinute:bool(dto.useWordsPerMinute,true),wordsPerMinute:Math.round(number(dto.wordsPerMinute,180,30,900)),
    countdown:Math.round(number(dto.countdown,3,0,15)),manual:bool(dto.manual,false),straightPreview:bool(dto.straightPreview,false)}
}

export function moveMarkers(before:string,after:string,markers:Marker[]) {
  if (!markers.length||before===after) return markers
  const shorter=Math.min(before.length,after.length)
  let start=0, suffix=0
  while(start<shorter&&before[start]===after[start])start++
  while(suffix<shorter-start&&before.at(-suffix-1)===after.at(-suffix-1))suffix++
  const end=before.length-suffix
  return markers.map(({name,offset})=>({name,offset:offset<start?offset:offset>=end?offset+after.length-before.length:start}))
}

export const keyActions = {
  play:['播放与暂停','None:Space'],up:['上一行','None:Up'],down:['下一行','None:Down'],
  slower:['减速','None:Left'],faster:['加速','None:Right'],pageUp:['上一页','None:PageUp'],pageDown:['下一页','None:PageDown'],
  'cue-prev':['上一个标记或段落','Control:PageUp'],'cue-next':['下一个标记或段落','Control:PageDown'],
  start:['稿首','None:Home'],end:['稿尾','None:End'],black:['黑屏与恢复','None:B'],escape:['退出输出','None:Escape'],
} as const
export type KeyAction = keyof typeof keyActions
export const keyBinding = (keys:Workspace['keys'],action:KeyAction) => keys[action] ?? keyActions[action][1]
export function keyCode(e:KeyboardEvent) {
  const modifiers=[e.altKey&&'Alt',e.ctrlKey&&'Control',e.shiftKey&&'Shift',e.metaKey&&'Windows'].filter(Boolean).join(', ')||'None'
  let key=e.key.replace(/^Arrow/,'')
  if(key===' ')key='Space'
  if(/^[a-z0-9]$/i.test(key))key=/^\d$/.test(key)?'D'+key:key.toUpperCase()
  if (['Control','Shift','Alt','Meta','Unidentified','Process','Dead','Tab'].includes(key)) return ''
  if (!/^(?:[A-Z]|D\d|F[1-9]|F1[0-2]|Space|Up|Down|Left|Right|PageUp|PageDown|Home|End|Escape|Enter|Delete|Backspace)$/.test(key)) return ''
  if (e.metaKey || (e.ctrlKey&&['T','W','N','R','L','F','P','S','D','H','J','U'].includes(key)) || ['F5','F6','F11','F12'].includes(key) ||
      (e.altKey&&['Left','Right','F4'].includes(key))) return ''
  return modifiers+':'+key
}
export const prettyKey = (value:string) => value.replace('None:','').replace('Control','Ctrl').replace(':',' + ')
    .replace(/\bD(\d)/g,'$1').replace(/^Space$/,'空格')

export function countUnits(text:string){
  let units=0, inWord=false
  for(const letter of text){
    const n=letter.codePointAt(0)!
    const cjk=(n>=0x3400&&n<=0x4dbf)||(n>=0x4e00&&n<=0x9fff)||(n>=0xf900&&n<=0xfaff)||(n>=0x20000&&n<=0x323af)||
      (n>=0x3041&&n<=0x30fa)||(n>=0xac00&&n<=0xd7a3)
    if(cjk){units++;inWord=false}
    else if(/[\p{L}\p{Nd}]/u.test(letter)){if(!inWord)units++;inWord=true}
    else inWord=false
  }
  return units
}
export const speedFor = (workspace:Workspace,units:number,distance:number) =>
  workspace.manual ? 0 : workspace.useWordsPerMinute&&units>0&&distance>0 ? distance*workspace.wordsPerMinute/(units*60) : workspace.speed
