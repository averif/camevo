export type Format = 'PNG' | 'JPG' | 'WebP' | 'BMP' | 'TIFF' | 'PDF'

export async function identify(file: File): Promise<Format> {
  if (file.size > 20 * 1024 ** 2) throw Error('Choose a file under 20 MB.')
  const bytes = new Uint8Array(await file.slice(0, 12).arrayBuffer())
  const header = String.fromCharCode(...bytes)
  if (header.startsWith('\x89PNG\r\n\x1a\n')) return 'PNG'
  if (header.startsWith('\xff\xd8\xff')) return 'JPG'
  if (header.startsWith('RIFF') && header.endsWith('WEBP')) return 'WebP'
  throw Error('Try a JPG, PNG or WebP image in this playground.')
}

function encode(canvas: HTMLCanvasElement, type: string) {
  return new Promise<Blob>((resolve, reject) => {
    canvas.toBlob(blob => blob?.type === type ? resolve(blob) :
      reject(Error('Your browser cannot export this format. Try PNG.')), type, 0.93)
  })
}

// A single PDF page with a JPEG image at 96 dpi. Offsets include the binary stream.
export function pdf(jpeg: Blob, width: number, height: number) {
  const w = width * .75
  const h = height * .75
  const size = w + ' ' + h
  const draw = 'q\n' + w + ' 0 0 ' + h + ' 0 0 cm\n/Photo Do\nQ\n'
  const parts: BlobPart[] = ['%PDF-1.4\n']
  let offset = 9
  let xref = 'xref\n0 6\n0000000000 65535 f \n'
  function object(id: number, ...content: (string | Blob)[]) {
    xref += String(offset).padStart(10, '0') + ' 00000 n \n'
    const blob = new Blob([id + ' 0 obj\n', ...content, '\nendobj\n'])
    parts.push(blob)
    offset += blob.size
  }
  object(1, '<< /Type /Catalog /Pages 2 0 R >>')
  object(2, '<< /Type /Pages /Kids [3 0 R] /Count 1 >>')
  object(3, '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ' + size +
    '] /Resources << /XObject << /Photo 4 0 R >> >> /Contents 5 0 R >>')
  object(4, '<< /Type /XObject /Subtype /Image /Width ' + width + ' /Height ' + height +
    ' /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ' + jpeg.size +
    ' >>\nstream\n', jpeg, '\nendstream')
  object(5, '<< /Length ' + draw.length + ' >>\nstream\n' + draw + 'endstream')
  return new Blob([...parts, xref, 'trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n' +
    offset + '\n%%EOF\n'], { type: 'application/pdf' })
}

// Uncompressed 24-bit RGB. BMP stores padded BGR rows in reverse order.
export function raster({ data, width, height }: ImageData, bmp: boolean) {
  const start = bmp ? 54 : 192
  const stride = bmp ? Math.ceil(width * 3 / 4) * 4 : width * 3
  const bytes = new Uint8Array(start + stride * height)
  const view = new DataView(bytes.buffer)
  const word = (at: number, value: number) => view.setUint16(at, value, true)
  const long = (at: number, value: number) => view.setUint32(at, value, true)
  if (bmp) {
    word(0, 0x4d42)
    long(2, bytes.length)
    long(10, start)
    long(14, 40)
    long(18, width)
    long(22, height)
    word(26, 1)
    word(28, 24)
    long(34, stride * height)
  } else {
    bytes.set([73, 73, 42, 0, 8])
    // TIFF tags: dimensions, channel depth, compression, RGB, one strip, resolution.
    const tags = [
      [256,4,width], [257,4,height], [258,3,172,3], [259,3,1], [262,3,2],
      [273,4,start], [277,3,3], [278,4,height], [279,4,stride * height],
      [282,5,180], [283,5,180], [296,3,2]
    ]
    word(8, tags.length)
    tags.forEach(([tag, type, value, count = 1], i) => {
      const pos = 10 + i * 12
      word(pos, tag)
      word(pos + 2, type)
      long(pos + 4, count)
      long(pos + 8, value)
    })
    word(172, 8)
    word(174, 8)
    word(176, 8)
    long(180, 96)
    long(184, 1)
  }
  let src = 0
  for (let y = 0; y < height; y++) {
    let dst = start + (bmp ? height - y - 1 : y) * stride
    for (let x = 0; x < width; x++, src += 4) {
      bytes[dst++] = data[src + (bmp ? 2 : 0)]
      bytes[dst++] = data[src + 1]
      bytes[dst++] = data[src + (bmp ? 0 : 2)]
    }
  }
  return new Blob([bytes], { type: bmp ? 'image/bmp' : 'image/tiff' })
}

export async function convert(source: string, format: Format, signal: AbortSignal) {
  const image = new Image()
  image.src = source
  await image.decode().catch(() => { throw Error('Cannot read this image. Try another file.') })
  signal.throwIfAborted()
  const { naturalWidth: width, naturalHeight: height } = image
  if (width * height > 16_000_000 || Math.max(width, height) > 8192)
    throw Error('Choose an image up to 16 megapixels and 8,192 pixels per side.')
  const canvas = document.createElement('canvas')
  canvas.width = width
  canvas.height = height
  const ctx = canvas.getContext('2d')
  if (!ctx) throw Error('Image conversion unavailable in this browser.')
  if (format !== 'PNG' && format !== 'WebP') {
    ctx.fillStyle = 'white'
    ctx.fillRect(0, 0, width, height)
  }
  ctx.drawImage(image, 0, 0)
  if (format === 'TIFF' || format === 'BMP')
    return raster(ctx.getImageData(0, 0, width, height), format === 'BMP')
  if (format === 'PDF') return pdf(await encode(canvas, 'image/jpeg'), width, height)
  return encode(canvas, format === 'JPG' ? 'image/jpeg' : 'image/' + format.toLowerCase())
}
