import {createRoot} from 'react-dom/client'
import {Controller} from './controller.tsx'
import {Output} from './output.tsx'
import {isOutputPage} from './paths.ts'
import './app.css'

const output=isOutputPage(location.pathname)
createRoot(document.getElementById('app')!).render(output?<Output/>:<Controller/>)
