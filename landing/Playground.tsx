import { useEffect, useRef, useState, type CSSProperties, type DragEvent } from 'react'
import { Check, Download, FileImage, FileText, Grid2x2, Image, Layers, LockKeyhole } from 'lucide-react'
import { convert, identify, type Format } from './convert'
import lake from './lake.jpg'
import coast from './coast.jpg'
import summit from './summit.jpg'

const choices = [
  ['PNG', Image, '#6173ff'], ['WebP', Layers, '#00ac85'], ['BMP', Grid2x2, '#e69a00'],
  ['PDF', FileText, '#fa4a19'], ['TIFF', FileImage, '#af41ef'], ['JPG', Image, '#248ee8']
] as const
type Source = { name: string, url: string, format: Format }
const samples: Source[] = [
  { name: 'Lake.jpg', url: lake, format: 'JPG' },
  { name: 'Coast.jpg', url: coast, format: 'JPG' },
  { name: 'Summit.jpg', url: summit, format: 'JPG' }
]
const sampleType = 'application/x-camevo-example'

function targetOf(event: DragEvent) {
  return (event.target as Element).closest<HTMLElement>('[data-format]')?.dataset.format as Format | undefined
}

export function Segment() {
  return <svg viewBox="0 0 400 400" aria-hidden>
    <path d="M104 30 Q101 24 109 21 A201 201 0 0 1 291 21 Q299 24 296 30 L250 110 Q247 116 240 113 A96 96 0 0 0 160 113 Q153 116 150 110 Z"/>
  </svg>
}

export function Playground() {
  const [source, setSource] = useState<Source>(samples[0])
  const [format, setFormat] = useState<Format>('WebP')
  const [hover, setHover] = useState<Format>()
  const [dragging, setDragging] = useState(false)
  const [result, setResult] = useState<{ url: string, size: number }>()
  const [error, setError] = useState('')
  const request = useRef(0)
  const name = source.name.replace(/\.[^.]+$/, '') + (format === source.format ? '-copy' : '') + '.' + format.toLowerCase()

  useEffect(() => () => {
    if (source.url.startsWith('blob:')) URL.revokeObjectURL(source.url)
  }, [source])

  useEffect(() => {
    const task = new AbortController()
    let url: string | undefined
    convert(source.url, format, task.signal).then(blob => {
      if (task.signal.aborted) return
      url = URL.createObjectURL(blob)
      setResult({ url, size: blob.size })
    }).catch(err => {
      if (!task.signal.aborted) setError(err.message)
    })
    return () => {
      task.abort()
      if (url) URL.revokeObjectURL(url)
    }
  }, [source, format])

  function select(next: Format, file = source) {
    request.current++
    if (next !== format || file !== source) {
      setResult(undefined)
      setError('')
      setSource(file)
      setFormat(next)
    } else if (result) setError('')
  }

  async function load(files: FileList, target?: Format) {
    const id = ++request.current
    if (files.length !== 1) return setError('Choose one image at a time.')
    const file = files[0]
    try {
      const type = await identify(file)
      if (request.current === id) {
        const alternative = type === 'PNG' ? 'WebP' : 'PNG'
        select(target ?? (type === format ? alternative : format),
          { name: file.name, url: URL.createObjectURL(file), format: type })
      }
    } catch (err) {
      if (request.current === id) setError((err as Error).message)
    }
  }

  function draggableFile(file: Source) {
    return {
      draggable: true,
      onDragStart(event: DragEvent) {
        event.dataTransfer.setData(sampleType, String(samples.indexOf(file)))
        event.dataTransfer.effectAllowed = 'copy'
      },
      onDragEnd() {
        setDragging(false)
        setHover(undefined)
      }
    }
  }

  function drop(event: DragEvent) {
    event.preventDefault()
    setDragging(false)
    setHover(undefined)
    const target = targetOf(event)
    if (event.dataTransfer.types.includes(sampleType)) {
      const sample = samples[Number(event.dataTransfer.getData(sampleType))]
      select(target ?? format, sample ?? source)
    } else void load(event.dataTransfer.files, target)
  }

  return <div className={'playground' + (dragging ? ' dragging' : '')}
    onDragOver={event => {
      event.preventDefault()
      event.dataTransfer.dropEffect = 'copy'
      setDragging(true)
      setHover(targetOf(event))
    }}
    onDragLeave={event => {
      if (!event.currentTarget.contains(event.relatedTarget as Node | null)) {
        setDragging(false)
        setHover(undefined)
      }
    }}
    onDrop={drop}>
    <div className="scene">
      <div className="slot original">
        <button className="photo" {...draggableFile(source)} aria-label="Next sample image"
          onClick={() => select(format, samples[(samples.indexOf(source) + 1) % samples.length])}>
          <img draggable={false} src={source.url} alt=""/>
          <strong>{source.name}</strong>
        </button>
        <span className="hint">Drag me</span>
      </div>
      <div className="wheel" role="group" aria-label="Choose an output format">
        {choices.map(([label, Icon, color], i) => <button key={label} data-format={label}
          style={{ '--angle': i * 60 + 'deg', '--icon': color } as CSSProperties}
          aria-pressed={format === label} className={(hover || format) === label ? 'active' : ''}
          onClick={() => select(label)}>
          <Segment/>
          <span><Icon/>{label}</span>
        </button>)}
        <div className="hub">{source.format}<b>→</b>{hover || format}</div>
      </div>
      <div className="slot output" aria-live="polite">
        {result && !error ? <a className="photo" href={result.url} download={name}>
          <img draggable={false} src={format === 'PDF' || format === 'TIFF' ? source.url : result.url} alt=""/>
          <strong>{name}</strong><i><Check size={18} strokeWidth={3}/></i>
          <small><Download size={14}/>Save · {result.size >= 1048576 ? (result.size / 1048576).toFixed(1) + ' MB' : Math.ceil(result.size / 1024) + ' KB'}</small>
        </a> : <span>{error ? 'No output' : 'Converting…'}</span>}
      </div>
    </div>
    <p role="status">{error || (dragging ? 'Drop on a format to convert.' : 'Drag a sample onto the wheel or tap a format.')}</p>
    <div className="samples" role="group" aria-label="Sample images">
      {samples.map(file => <button key={file.name} {...draggableFile(file)}
        aria-pressed={file === source} onClick={() => select(format, file)}>
        <img src={file.url} draggable={false} alt={file.name}/>
      </button>)}
    </div>
    <small className="privacy"><LockKeyhole size={13}/>Or drop your own JPG, PNG or WebP · 20 MB max</small>
  </div>
}
