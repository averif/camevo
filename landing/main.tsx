import React, { useEffect, useRef, useState } from 'react'
import { ArrowUp, Crop, Minimize2, RotateCw, Scaling, Files, MapPinOff } from 'lucide-react'
import { createRoot } from 'react-dom/client'
import { ArrowDownToLine, ArrowRight, Check, ChevronDown, Command, FileImage, FileText, FolderCheck, Image, Layers, Menu, MousePointer2, MousePointerClick, Play, ShieldCheck, WifiOff, X, Zap } from 'lucide-react'
import '@fontsource-variable/dm-sans'
import '@fontsource/instrument-serif/400-italic.css'
import photo from './lake.jpg'
import './style.css'

const formats = [
  ['PNG', '#428bf6'], ['JPG', '#ff692a'], ['WebP', '#17ac81'],
  ['PDF', '#ed5357'], ['TIFF', '#9669e7'], ['AVIF', '#e99a20']
] as const

const steps = [
  [MousePointerClick, 'Drag a photo', 'Grab one image or a whole selection in File Explorer. Keep holding the mouse button.'],
  [Command, 'Tap Shift', 'Release Shift to see the formats available for your selection. Tap Ctrl instead for image tools.'],
  [FolderCheck, 'Drop to convert', 'Release the files over a format. Camevo saves the new copies alongside your originals.']
] as const

const questions = [
  ['Is Camevo free?', 'The downloadable preview is unrestricted. The planned Microsoft Store edition includes 30 free conversions each month, with a one-time Pro purchase for unlimited conversions. File actions are free.'],
  ['Which formats can I convert?', 'Open JPG, PNG, WebP, HEIC, TIFF, AVIF, SVG and BMP files. Choose JPG, PNG, WebP, TIFF, AVIF or PDF as your output. The wheel shows compatible formats for your selection.'],
  ['Do my files leave my computer?', 'All image processing happens on your Windows PC. You can disconnect from the internet and keep converting.'],
  ['What happens to the original files?', 'Camevo writes a separate copy and adds a number if the name is already taken. Undo moves the latest outputs to the Recycle Bin.'],
  ['What else can I do with the wheel?', 'Tap Ctrl while dragging to compress, resize, crop, rotate or flip, strip metadata, or combine multiple photos into a PDF.'],
  ['Can I use the keyboard?', 'Select files in Explorer and press Ctrl + Alt + Space. Use the arrow keys to choose a format, Enter to apply it, or Esc to cancel. You can change the shortcut in Settings.']
]

function Brand() {
  return <a className="brand" href="#top">
    <img className="mark" src="./camevo.png" width="40" height="40" alt=""/>
    <img className="wordmark" src="./wordmark.svg" width="105" height="22" alt="Camevo"/>
  </a>
}

function Wheel() {
  const [choice, select] = useState(1)
  const [format] = formats[choice]
  return <div className="scene" role="group" aria-label="Example conversion. Choose an output format">
    <div className="wheel">
      {formats.map(([label, color], index) => {
        const angle = index * 60
        const selected = choice === index
        const Icon = [Image, FileImage, Layers, FileText, FileImage, Image][index]
        return <button key={label} aria-pressed={selected} onClick={() => select(index)}
          style={{ '--angle': angle + 'deg', '--color': color } as React.CSSProperties}>
          <svg viewBox="0 0 400 400" aria-hidden="true">
            <path d="M104 30 Q101 24 109 21 A201 201 0 0 1 291 21 Q299 24 296 30 L250 110 Q247 116 240 113 A96 96 0 0 0 160 113 Q153 116 150 110 Z" />
          </svg>
          <span><Icon />{label}</span>
        </button>
      })}
      <div className="original"><img src={photo} alt="Mountain lake" />Lake.heic</div>
      {choice === 1 && <MousePointer2 className="pointer" aria-hidden="true" />}
    </div>
    <div className="result" aria-live="polite">
      <img src={photo} alt="" />
      <div><strong>Lake.{format.toLowerCase()}</strong><small>Conversion complete</small></div>
      <Check key={format} aria-hidden="true" />
    </div>
  </div>
}

const tools = [
  [Crop, 'Crop', 'Frame a single photo by hand or apply the same aspect ratio to a whole batch.', 'Square crop'],
  [Scaling, 'Resize', 'Fit photos inside a custom width and height while keeping their proportions.', 'Fit within 320 × 240'],
  [RotateCw, 'Rotate & flip', 'Turn a sideways photo upright or mirror it horizontally or vertically.', '90° clockwise'],
  [Minimize2, 'Compress', 'Choose a compression level. Camevo only saves a copy when it’s smaller.', 'Smaller copy'],
  [MapPinOff, 'Strip metadata', 'Remove embedded details like GPS coordinates and camera information before sharing.', 'Location removed'],
  [Files, 'Combine', 'Turn a selection of images into a single PDF, with one image per page.', 'Lake.pdf']
] as const

function ToolShowcase() {
  const [active, setActive] = useState(0)
  const [Icon, name, description, example] = tools[active]
  return <section className="wrap showcase" id="tools">
    <div>
      <h2>One wheel.<br/><em>Six image tools.</em></h2>
      <p>Tap <kbd>Ctrl</kbd> while dragging to open File tools.</p>
      <div className="choices">{tools.map(([Symbol, label], index) =>
        <button key={label} aria-pressed={active === index} onClick={() => setActive(index)}>
          <Symbol size={18}/>{label}
        </button>)}</div>
    </div>
    <div className="sample" aria-live="polite">
      <div className="canvas" key={name}>
        <div className="print" data-tool={name}><img src={photo} alt=""/></div>
        <span><Icon size={17}/>{example}</span>
      </div>
      <p>{description}</p>
    </div>
  </section>
}

function App() {
  useEffect(() => {
    if (!('IntersectionObserver' in window)) return
    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) {
        if (entry.isIntersecting) {
          entry.target.classList.add('entered')
          observer.unobserve(entry.target)
        }
      }
    })
    document.querySelectorAll('section, footer .brand').forEach(node => observer.observe(node))
    return () => observer.disconnect()
  }, [])
  const dialog = useRef<HTMLDialogElement>(null)
  const [menu, showMenu] = useState(false)
  const download = () => dialog.current?.showModal()
  return <div id="top">
    <header><div className="wrap bar">
      <Brand />
      <nav className={menu ? 'open' : ''} onClick={() => showMenu(false)}>
        <a href="#how">How it works</a><a href="#tools">Tools</a><a href="#formats">Formats</a><a href="#faq">FAQ</a>
      </nav>
      <button className="btn dark" onClick={download}>Download <ArrowDownToLine size={17}/></button>
      <button className="menu" aria-label="Toggle navigation" aria-expanded={menu} onClick={() => showMenu(!menu)}>{menu ? <X/> : <Menu/>}</button>
    </div></header>
    <main>
      <div className="hero wrap">
        <div className="intro">
          <div className="tag"><span className="windows"/>Built for Windows</div>
          <h1>Drag. Drop.<br/><em>Convert.</em></h1>
          <p>Convert images right in File Explorer. Drag a file, tap Shift, and drop it on the format you want.</p>
          <div className="actions">
            <button className="btn orange" onClick={download}><span className="windows"/>Download for Windows</button>
            <a className="watch" href="#how"><Play size={16} fill="currentColor"/>How it works</a>
          </div>
          <div className="benefits"><span><WifiOff/>Offline conversions</span><span><ShieldCheck/>Originals safe</span><span><Zap/>Batch ready</span></div>
        </div>
        <Wheel/>
      </div>
      <section id="how" className="wrap">
        <h2>How it <em>works.</em></h2>
        <div className="steps">{steps.map(([Icon,title,copy]) => <article key={title}><Icon/><h3>{title}</h3><p>{copy}</p></article>)}</div>
      </section>
      <ToolShowcase/>
      <section id="formats" className="wrap">
        <h2>43 ways to <em>convert.</em></h2>
        <div className="matrix">{['JPG','PNG','WebP','HEIC','TIFF','AVIF','SVG','BMP'].map(input =>
          <div key={input}><strong>{input}</strong><ArrowRight size={18}/><span>{formats.map(([name]) => name).filter(name => name !== input).join(' · ')}</span></div>)}</div>
      </section>
      <section className="wrap shortcut">
        <div className="keys"><kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Space</kbd></div>
        <div>
          <h2>Prefer the <em>keyboard?</em></h2>
          <p>Select files in Explorer and press Ctrl + Alt + Space to open the wheel. Use the arrow keys to pick a format and Enter to convert. Change the shortcut anytime in Settings.</p>
        </div>
      </section>
      <section id="faq" className="wrap">
        <h2>Common <em>questions.</em></h2>
        {questions.map(([title,copy]) => <details key={title}><summary>{title}<ChevronDown/></summary><p>{copy}</p></details>)}
      </section>
      <section className="closing">
        <h2>Try it on your <em>next photo.</em></h2>
        <button className="btn orange" onClick={download}><span className="windows"/>Download for Windows</button>
      </section>
    </main>
    <footer><div className="wrap">
      <div className="footlinks">
        <a href="#how">How it works</a><a href="#tools">Tools</a><a href="#formats">Formats</a>
        <a href="#faq">FAQ</a>
        <a href="./legal/privacy.html">Privacy</a><a href="./legal/terms.html">Terms</a><a href="./legal/refunds.html">Refunds</a>
        <a href="#top">Back to top <ArrowUp size={16}/></a>
      </div>
      <Brand/>
    </div></footer>
    <dialog ref={dialog} aria-labelledby="download-title">
      <button className="close" aria-label="Close" onClick={() => dialog.current?.close()}><X/></button>
      <h3 id="download-title">Camevo for Windows</h3>
      <p>This unsigned x64 preview still uses our former name, WheelConvt. Tested on Windows 11.</p>
      <p>Extract the ZIP, then open <strong>WheelConvt.exe</strong>. Keep the extracted files together.</p>
      <a className="btn orange" download href="/WheelConvt-x64.zip"><ArrowDownToLine size={18}/>Download ZIP</a>
    </dialog>
  </div>
}

createRoot(document.getElementById('root')!).render(<App/>)
