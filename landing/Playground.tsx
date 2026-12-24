import { useEffect, useRef, useState, type CSSProperties, type DragEvent } from 'react'
import { Download, FileImage, FileText, Grid2x2, Image, Layers, RotateCcw, MousePointer2 } from 'lucide-react'
import { convert, identify, type Format } from './convert'
import lake from './lake.jpg'
import coast from './coast.jpg'
import summit from './summit.jpg'

const choices = [
  ['PNG', Image], ['WebP', Layers], ['BMP', Grid2x2],
  ['PDF', FileText], ['TIFF', FileImage], ['JPG', Image]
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
  const [opened, setOpened] = useState(false)
  const [source, setSource] = useState<Source>(samples[0])
  const [format, setFormat] = useState<Format>('WebP')
  const [hover, setHover] = useState<Format>()
  const [dragging, setDragging] = useState(false)
  const [result, setResult] = useState<{ url: string, size: number }>()
  const [error, setError] = useState('')
  const request = useRef(0)
  const sampleButton = useRef<HTMLButtonElement>(null)
  const firstChoice = useRef<HTMLButtonElement>(null)
  const name = source.name.replace(/\.[^.]+$/, '') + (format === source.format ? '-copy' : '') + '.' + format.toLowerCase()

  useEffect(() => () => {
    if (source.url.startsWith('blob:')) URL.revokeObjectURL(source.url)
  }, [source])

  useEffect(() => {
    if (!opened) return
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
  }, [opened, source, format])

  function reset() {
    request.current++
    setOpened(false)
    requestAnimationFrame(() => sampleButton.current?.focus({ preventScroll: true }))
    setSource(samples[0])
    setFormat('WebP')
    setError('')
    setResult(undefined)
  }

  function select(next: Format, file = source) {
    request.current++
    setOpened(true)
    if (!opened || next !== format || file !== source) {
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
        setError('')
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

  const showWheel = opened || dragging
  return <div className={'playground' + (showWheel ? ' expanded' : '') + (dragging ? ' dragging' : '')}
    onKeyDown={event => { if (event.key === 'Escape') reset() }}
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
      <div className="samples" role="group" aria-label="Sample images">
        {samples.map(file => <button key={file.name} className="photo" {...draggableFile(file)}
          ref={file === samples[0] ? sampleButton : undefined}
          tabIndex={showWheel ? -1 : 0} onClick={event => {
            select(format, file)
            if (event.detail === 0) requestAnimationFrame(() => firstChoice.current?.focus())
          }} aria-label={'Try ' + file.name}>
          <img src={file.url} draggable={false} alt=""/>
          {file === samples[0] && <strong>{file.name}</strong>}
        </button>)}
        <MousePointer2 className="cursor" aria-hidden/>
      </div>
      {showWheel && <div className="wheel" role="group" aria-label="Choose an output format">
        {choices.map(([label, Icon], i) => <button key={label} data-format={label} ref={i === 0 ? firstChoice : undefined}
          style={{ '--angle': i * 60 + 'deg' } as CSSProperties}
          aria-pressed={format === label} className={(hover || format) === label ? 'active' : ''}
          onClick={() => select(label)}>
          <Segment/>
          <span><Icon/>{label}</span>
        </button>)}
        <div className="hub">{source.format}<b>→</b>{hover || format}</div>
      </div>}
    </div>
    <div className="try" aria-live="polite">
      {dragging ? <strong>Drop on a format</strong> : error ? <p role="alert">{error}</p> :
        opened ? result ? <a className="save" href={result.url} download={name}>
          <Download size={16}/><strong>Save {name}</strong>
          <small>{result.size >= 1048576 ? (result.size / 1048576).toFixed(1) + ' MB' : Math.ceil(result.size / 1024) + ' KB'}</small>
        </a> : <span>Converting…</span> :
        <><strong>Drag or tap a sample to try it</strong><small>Or drop your own JPG, PNG or WebP here</small></>}
      {!dragging && (opened || error) && <button onClick={reset}><RotateCcw size={13}/>Back to samples</button>}
    </div>
  </div>
}
