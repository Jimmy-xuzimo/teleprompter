import {copyFile, mkdir} from 'node:fs/promises'
import {join} from 'node:path'
import {defineConfig} from 'vite'

export default defineConfig({
  plugins: [{
    name: 'static-output-page',
    async writeBundle({dir = 'dist'}) {
      const output = join(dir, 'output')
      await mkdir(output, {recursive: true})
      await copyFile(join(dir, 'index.html'), join(output, 'index.html'))
    },
  }],
})
