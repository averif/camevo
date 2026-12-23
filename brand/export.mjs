import { readFileSync, writeFileSync } from 'node:fs'
import { Resvg } from '@resvg/resvg-js'

const path = file => new URL(file, import.meta.url)
const svg = readFileSync(path('Camevo.svg'))
const png = width => new Resvg(svg, { fitTo: { mode: 'width', value: width } }).render().asPng()

for (const [file, size] of Object.entries({
  'Camevo.png': 1254, 'Icon.png': 44, 'StoreLogo.png': 50, 'Tile.png': 150,
  '../landing/public/favicon.png': 32, '../landing/public/camevo.png': 512
})) writeFileSync(path(file), png(size))

// Each entry references a complete transparent PNG. ICO encodes 256 as zero.
const sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
const directory = Buffer.alloc(6 + sizes.length * 16)
directory.writeUInt16LE(1, 2)
directory.writeUInt16LE(sizes.length, 4)
let offset = directory.length
const frames = sizes.map((size, index) => {
  const frame = png(size)
  const entry = 6 + index * 16
  directory[entry] = directory[entry + 1] = size % 256
  directory.writeUInt16LE(1, entry + 4)
  directory.writeUInt16LE(32, entry + 6)
  directory.writeUInt32LE(frame.length, entry + 8)
  directory.writeUInt32LE(offset, entry + 12)
  offset += frame.length
  return frame
})
writeFileSync(path('Camevo.ico'), Buffer.concat([directory, ...frames]))

// The two masters stay independently editable. Combined logos have no font dependency.
const inner = source => source.toString().split('</title>')[1].split('</svg>')[0]
const letters = inner(readFileSync(path('Wordmark.svg')))
const symbol = inner(svg)
writeFileSync(path('../landing/public/wordmark.svg'), readFileSync(path('Wordmark.svg')))
const logo = color => `<g transform="scale(4.19)">${symbol}</g>
  <g transform="translate(170 23)">${letters.replace('#211f1d', color)}</g>`
for (const [name, ink] of [['Light', '#211f1d'], ['Dark', '#fcfbf8']]) {
  writeFileSync(path(`Camevo-on-${name}.svg`),
    `<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 673 151" role="img" aria-labelledby="title">
  <title id="title">Camevo</title>
  ${logo(ink)}
</svg>\n`)
}
const palette = ['#f45b25', '#211f1d', '#eeeae4']
const sample = (size, x) => `<image x="${x}" y="${531-size/2}" width="${size}" height="${size}" href="data:image/png;base64,${png(size).toString('base64')}"/>`
const board = `<svg xmlns="http://www.w3.org/2000/svg" width="1080" height="680" xmlns:xlink="http://www.w3.org/1999/xlink">
  <rect width="1080" height="680" fill="#fcfbf8"/>
  <g transform="translate(120 92) scale(1.25)">${logo('#211f1d')}</g>
  <rect y="376" width="540" height="304" fill="#211f1d"/>
  <rect x="540" y="376" width="540" height="304" fill="#eeeae4"/>
  <image x="146" y="404" width="248" height="248" href="data:image/png;base64,${png(248).toString('base64')}"/>
  ${sample(128,598)}${sample(64,772)}${sample(48,879)}${sample(32,961)}${sample(16,1022)}
  ${palette.map((fill,i)=>`<rect y="364" x="${360*i}" width="360" height="12" fill="${fill}"/>`).join('')}
</svg>`.replaceAll(' href=', ' xlink:href=')
writeFileSync(path('Preview.png'), new Resvg(board).render().asPng())
