import assert from 'node:assert/strict'
import test from 'node:test'
import { identify, pdf, raster } from './convert.ts'

test('Input detection uses file headers and rejects unsupported or oversized files', async () => {
  assert.equal(await identify(new File([Uint8Array.of(255, 216, 255)], 'wrong.png')), 'JPG')
  assert.equal(await identify(new File(['RIFF1234WEBP'], 'image')), 'WebP')
  assert.equal(await identify(new File([Uint8Array.of(137), 'PNG\r\n\x1a\n'], 'image')), 'PNG')
  await assert.rejects(identify(new File(['invalid'], 'image.jpg')), /Try a JPG/)
  await assert.rejects(identify({ size: 20 * 1024 ** 2 + 1 }), /20 MB/)
})

// A single pixel per row forces BMP padding. Distinct rows detect flipping.
const image = { width: 1, height: 2, data: Uint8Array.of(1, 2, 3, 255, 4, 5, 6, 255) }

test('BMP stores bottom-up BGR pixels and aligns rows to four bytes', async () => {
  const bytes = await raster(image, true).arrayBuffer()
  const view = new DataView(bytes)
  assert.equal(view.getUint16(0, true), 0x4d42)
  assert.equal(view.getUint32(2, true), bytes.byteLength)
  const offset = view.getUint32(10, true)
  assert.deepEqual([...new Uint8Array(bytes, offset)], [6, 5, 4, 0, 3, 2, 1, 0])
})

test('TIFF directory points to one strip of RGB pixels in source order', async () => {
  const bytes = await raster(image, false).arrayBuffer()
  const view = new DataView(bytes)
  assert.equal(view.getUint16(2, true), 42)
  const directory = view.getUint32(4, true)
  const tags = new Map()
  for (let i = 0; i < view.getUint16(directory, true); i++) {
    const entry = directory + 2 + i * 12
    tags.set(view.getUint16(entry, true), view.getUint32(entry + 8, true))
  }
  assert.equal(tags.get(256), 1)
  assert.equal(tags.get(257), 2)
  assert.deepEqual([...new Uint8Array(bytes, tags.get(273), tags.get(279))], [1, 2, 3, 4, 5, 6])
})

test('PDF offsets account for binary data and retain image proportions', async () => {
  const jpeg = new Blob([Uint8Array.of(255, 216, 255, 0, 255, 217)])
  const bytes = await pdf(jpeg, 640, 427).arrayBuffer()
  const text = Buffer.from(bytes).toString('latin1')
  assert.match(text, /MediaBox \[0 0 480 320\.25\]/)
  const offset = Number(text.match(/startxref\n(\d+)/)[1])
  const xref = text.slice(offset).split('\n')
  assert.equal(xref[0], 'xref')
  for (let id = 1; id <= 5; id++) {
    const at = Number(xref[id + 2].slice(0, 10))
    assert.equal(text.slice(at, at + 7), id + ' 0 obj')
  }
})
