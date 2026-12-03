import {Unzip,UnzipInflate} from 'fflate'
import MarkdownIt from 'markdown-it'
import {SaxesParser} from 'saxes'
import {lineEndings,TEXT_LIMIT,FILE_LIMIT} from './model.ts'

const markdown=new MarkdownIt({html:false,linkify:false,typographer:false})
const xmlLimit=25*1024*1024
const wordNamespaces=new Set([
  'http://schemas.openxmlformats.org/wordprocessingml/2006/main',
  'http://purl.oclc.org/ooxml/wordprocessingml/main',
])

function decodeText(bytes:Uint8Array,legacy:boolean){
  const skip=(first:number,second:number)=>bytes[0]===first&&bytes[1]===second
  if(skip(0xff,0xfe))return new TextDecoder('utf-16le',{fatal:true}).decode(bytes)
  if(skip(0xfe,0xff))return new TextDecoder('utf-16be',{fatal:true}).decode(bytes)
  if(legacy&&!skip(0xef,0xbb))return new TextDecoder('gb18030',{fatal:true}).decode(bytes)
  return new TextDecoder('utf-8',{fatal:true}).decode(bytes)
}

function markdownText(source:string){
  const output:string[]=[], list:Array<{number:number|null;item:boolean}>=[]
  function inline(tokens:ReturnType<typeof markdown.parse>):string{
    return tokens.map(token=>{
      if(['text','code_inline','html_inline'].includes(token.type))return token.content
      if(token.type==='image')return token.children?inline(token.children):token.content
      return token.type==='softbreak'?' ':token.type==='hardbreak'?'\n':''
    }).join('')
  }
  for(const token of markdown.parse(source,{})){
    if(token.type==='bullet_list_open'||token.type==='ordered_list_open')
      list.push({number:token.type==='ordered_list_open'?Number(token.attrGet('start')??1):null,item:false})
    if(token.type==='bullet_list_close'||token.type==='ordered_list_close')list.pop()
    if(token.type==='list_item_open'&&list.length)list[list.length-1].item=true
    if(token.type==='inline'||token.type==='fence'||token.type==='code_block'){
      const row=list.at(-1)
      const prefix=row?.item?'  '.repeat(list.length-1)+(row.number===null?'• ':String(row.number++)+'. '):''
      if(row)row.item=false
      output.push(prefix+(token.type==='inline'?inline(token.children??[]):token.content)+(list.length?'\n':'\n\n'))
    }
  }
  return output.join('')
}

function wordText(bytes:Uint8Array){
  const parts:Uint8Array[]=[]
  let size=0,found=false
  const unzip=new Unzip(file=>{
    if(file.name!=='word/document.xml'||found)return
    found=true
    if(file.originalSize!==undefined&&file.originalSize>xmlLimit) throw Error('Word 正文体积超过限制。')
    file.ondata=(error,chunk)=>{
      if(error)throw error
      size+=chunk.length
      if(size>xmlLimit)throw Error('Word 正文体积超过限制。')
      parts.push(chunk)
    }
    file.start()
  })
  unzip.register(UnzipInflate)
  for(let offset=0;offset<bytes.length;offset+=4096){
    const end=Math.min(offset+4096,bytes.length)
    unzip.push(bytes.subarray(offset,end),end===bytes.length)
  }
  if(!found||!parts.length)throw Error('这个 Word 文件缺少正文。')
  const decoder=new TextDecoder('utf-8',{fatal:true})
  const parser=new SaxesParser({xmlns:true})
  const output:string[]=[]
  let inBody=false, inText=false, paragraph:string[]|null=null, numbered=false
  parser.on('doctype',()=>{throw Error('Word 文件包含不受支持的文档定义。')})
  parser.on('opentag',tag=>{
    if(!wordNamespaces.has(tag.uri))return
    if(tag.local==='body')inBody=true
    if(!inBody)return
    if(tag.local==='p'){paragraph=[];numbered=false}
    if(!paragraph)return
    if(tag.local==='numPr')numbered=true
    if(tag.local==='t')inText=true
    if(tag.local==='br'||tag.local==='cr')paragraph.push('\n')
    if(tag.local==='tab')paragraph.push('\t')
  })
  parser.on('text',value=>{if(inText&&paragraph)paragraph.push(value)})
  parser.on('closetag',tag=>{
    if(!wordNamespaces.has(tag.uri))return
    if(tag.local==='t')inText=false
    if(tag.local==='p'&&paragraph){output.push((numbered?'• ':'')+paragraph.join(''));paragraph=null}
    if(tag.local==='body')inBody=false
  })
  for(const chunk of parts)parser.write(decoder.decode(chunk,{stream:true}))
  parser.write(decoder.decode()).close()
  return output.join('\n')
}

self.addEventListener('message',(event:MessageEvent<{name:string;content:ArrayBuffer;legacy:boolean}>)=>{
  try{
    const {name,content,legacy}=event.data, bytes=new Uint8Array(content)
    if(bytes.byteLength>FILE_LIMIT)throw Error('文件不能超过 50 MB。')
    const ext=name.slice(name.lastIndexOf('.')).toLowerCase()
    const raw=ext==='.docx'?wordText(bytes):ext==='.md'?markdownText(decodeText(bytes,false)):ext==='.txt'?decodeText(bytes,legacy):null
    if(raw===null)throw Error('请选择 TXT、DOCX 或 Markdown 文件。')
    const text=lineEndings(raw).trim()
    if(!text)throw Error('文件没有可提取的正文。')
    if(text.length>TEXT_LIMIT)throw Error('单篇稿件最多支持 30 万字符。')
    self.postMessage({text})
  }catch(error){
    const message=error instanceof TypeError
      ?'文本编码无法识别。旧版中文 TXT 可以切换到 GB18030 后重试。'
      :error instanceof Error?error.message:'无法读取稿件。'
    self.postMessage({error:message})
  }
})
