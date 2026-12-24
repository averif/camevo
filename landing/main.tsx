import { useRef, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { Files, LockKeyhole, WifiOff, Undo2, ArrowDownToLine, ArrowUp, ChevronDown, FileText, FileSpreadsheet, Film, FolderArchive, Image, Music, Presentation, Subtitles, X } from 'lucide-react'
import '@fontsource-variable/dm-sans'
import { Playground } from './Playground'
import { Wheel } from './Wheel'
import './style.css'

const features = [
  [Image, 'Images', 'HEIC → JPG', 'Convert JPG, PNG, WebP, TIFF and AVIF. Bring in HEIC, SVG and BMP too. Compress, resize, crop, rotate or flip, strip metadata, or combine photos into one PDF. Use presets or set your own dimensions.'],
  [Presentation, 'PDF & slides', 'PDF → PPTX', 'Split, merge, extract, rotate, compress or change PDF passwords. Turn pages into JPGs, PNGs or image slides. Export embedded text to TXT, Markdown, DOCX, EPUB or XLSX. Export PPT and PPTX to PDF or images with simplified formatting.'],
  [FileText, 'Documents', 'DOCX → EPUB', 'Move text between TXT, Markdown, DOCX and EPUB, or export to HTML. Read RTF, zipped RTFD, plain text clippings and older XML-based Pages files. Exports focus on paragraphs and omit pictures and rich formatting.'],
  [FileSpreadsheet, 'Spreadsheets', 'CSV → XLSX', 'Convert saved cell values between CSV, TSV, XLSX and ODS, import XLS or print rows to PDF. CSV and TSV take the first sheet. Charts, styles and macros stay in the original.'],
  [FolderArchive, 'Archives', 'RAR → ZIP', 'Repack ZIP, TAR and GZIP, or convert a RAR archive into any of the three. Create a ZIP from selected files or extract an archive beside the original.'],
  [Subtitles, 'Subtitles', 'SRT → VTT', 'Switch between SRT and WebVTT, export dialogue to plain text or shift subtitle timing to match your video.'],
  [Music, 'Audio', 'WAV → FLAC', 'Convert MP3, M4A, WAV, FLAC, Ogg Vorbis, Opus and AIFF, or import WMA. Trim, normalize or merge up to 16 tracks into FLAC. Pick an MP3 bitrate to compress audio.', true],
  [Film, 'Video', 'MOV → MP4', 'Convert MP4, MOV, MKV and WebM, import AVI or WMV, create silent GIFs or extract MP3 audio. Compress, trim, crop, resize, mute, save a PNG frame or merge up to 16 clips in your chosen order.', true],
] as const

const questions = [
  ['What can I try on this page?', 'Drag a sample or drop one JPG, PNG or WebP up to 20 MB, 16 megapixels and 8,192 pixels per side. Click a wheel format and save the result below the wheel. Animated files use a still frame. PNG and WebP keep transparency. Other outputs use white behind transparent areas. PDF embeds a JPEG.'],
  ['Do my files leave my device?', 'The playground runs in your browser without uploading your image. The Windows app also converts offline. Share opens the Windows share sheet so you can choose where to send a file.'],
  ['Can I convert a whole batch?', 'Yes. Drag a selection in Explorer and the wheel shows compatible options. Follow progress or cancel a running job. Conversions create separate files and number duplicate names. Undo sends the latest outputs to the Recycle Bin.'],
  ['Can I use the keyboard?', 'Select files in Explorer and press Ctrl + Alt + Space. Use the arrow keys to choose, Enter to apply or Esc to cancel. You can change the shortcut and all three wheel keys in Settings.'],
  ['What does the preview include?', 'The downloadable preview is an earlier, unrestricted Windows x64 build. Features vary by build. Audio and video require the private media preview. The planned Microsoft Store edition includes 30 free jobs each month, free file actions and a one-time Pro upgrade for unlimited conversions. Store purchases are not live.']
]

const demos = [
  { key: 'Shift', title: 'Convert', items: [
    ['PNG', 'Keep transparency in a PNG.'], ['JPG', 'Turn HEIC photos into JPGs.'],
    ['WEBP', 'Make a WebP for your website.'], ['PDF', 'Save an image as a PDF page.'],
    ['TIFF', 'Export a TIFF for editing.'], ['AVIF', 'Create a compact AVIF image.']
  ] },
  { key: 'Ctrl', title: 'Edit', items: [
    ['Compress', 'Reduce image size with a preset or custom quality.'],
    ['Resize', 'Set dimensions or scale by percentage.'],
    ['Crop', 'Frame a photo with a preset or custom crop.'],
    ['Rotate / Flip', 'Rotate or flip your selection.'],
    ['Strip metadata', 'Remove embedded image metadata.']
  ] },
  { key: 'Alt', title: 'Organize', items: [
    ['Share', 'Choose a destination in Windows Share.'], ['Float', 'Keep files on a floating shelf between windows.'],
    ['Copy', 'Copy files to a destination folder.'], ['Move', 'Confirm a new location for the original files.'],
    ['Copy Path', 'Copy full paths, one per line.'], ['Terminal', 'Open a terminal in the selected folder.']
  ] }
]

function Shortcuts() {
  const [active, setActive] = useState(0)
  const descriptions = [
    'Drop a photo or an entire selection on a format. Camevo shows only the options that work for every file.',
    'Use a crop preset, enter a custom size or combine photos into a PDF. The tools change with your selection.',
    'Keep files on a floating shelf as you switch windows, share a folder or copy several paths at once.'
  ]
  return <section id="how" className="block shortcuts">
    <div>
      <h2>Three shortcuts for your files.</h2>
      <p>Tap a key while dragging in File Explorer. Select a shortcut below to explore the wheel for photos.</p>
      <div className="switches">{demos.map((demo, i) =>
        <button key={demo.key} aria-pressed={active === i} onClick={() => setActive(i)}>
          <kbd>{demo.key}</kbd>{demo.title}
        </button>)}</div>
      <p>{descriptions[active]}</p>
    </div>
    <WheelPreview key={active} demo={demos[active]}/>
  </section>
}

const presets: Record<string, string[]> = {
  Compress: ['Smaller', 'Smallest', 'Custom…'],
  Resize: ['50%', '25%', '3840 px', '1920 px', '1280 px', '640 px', 'Custom…'],
  Crop: ['1:1', '4:3', '3:2', '16:9', '9:16', 'Custom…'],
  'Rotate / Flip': ['90° right', '90° left', '180°', 'Flip horizontal', 'Flip vertical'],
  'Strip metadata': []
}

function WheelPreview({ demo }: { demo: typeof demos[number] }) {
  const [index, setIndex] = useState(1)
  const [preset, setPreset] = useState<string>()
  const [label, description] = demo.items[index]
  const hub = demo.key === 'Shift' ? 'HEIC → ' + label : preset ?? label
  return <article>
    <Wheel title={demo.title + ' preview'} labels={demo.items.map(item => item[0])}
      active={index} hub={hub} presets={demo.key === 'Ctrl' ? presets[label] : undefined}
      preset={preset} onPreset={setPreset} onSelect={i => { setIndex(i); setPreset(undefined) }}/>
    <p aria-live="polite">{description}</p>
  </article>
}

function Brand() {
  return <a className="brand" href="#top"><span className="mark" aria-hidden="true">
    {Array.from({ length: 8 }, (_, i) => <i key={i} style={{ transform: 'rotate(' + i * 45 + 'deg)' }} />)}
  </span>Camevo</a>
}

function App() {
  const dialog = useRef<HTMLDialogElement>(null)
  const [available, setAvailable] = useState<boolean>()
  async function download() {
    dialog.current?.showModal()
    try {
      const response = await fetch('./WheelConvt-x64.zip', { method: 'HEAD' })
      setAvailable(response.ok && !response.headers.get('content-type')?.includes('text/html'))
    } catch { setAvailable(false) }
  }

  return <div id="top">
    <header><div className="wrap bar">
      <Brand/>
      <nav><a href="#how">How it works</a><a href="#features">Formats</a><a href="#privacy">Privacy</a><a href="#faq">FAQ</a></nav>
      <button className="btn dark" onClick={download}><span className="windows"/>Get Camevo</button>
    </div></header>
    <main className="wrap">
      <section className="hero" id="playground">
        <h1>Convert files offline,<br/>right in File Explorer.</h1>
        <p className="intro">Drag a file, tap <kbd>Shift</kbd> and drop it on the format you need.{' '}<br/>
          Camevo saves a new copy on your Windows PC.</p>
        <Playground/>
      </section>
      <section className="numbers" aria-label="Desktop features">
        <article><strong>212</strong><h3>Conversion options</h3><p>127 format pairs and 85 more in the private media preview.</p></article>
        <article><strong>26</strong><h3>Editing tools</h3><p>Crop photos, merge PDFs and shift subtitles. Includes 11 private preview tools.</p></article>
        <article><strong>6</strong><h3>File actions</h3><p>Share, float, copy, move, copy paths or launch a terminal.</p></article>
      </section>
      <Shortcuts/>
      <section id="features" className="block split">
        <div><h2>Supported formats</h2><p>Choose a file type to see what you can convert, edit and export.</p></div>
        <div>{features.map(([Icon, label, pair, description, preview]) =>
          <details key={label} id={label.split(' ')[0]}>
            <summary><Icon/>{label}<small>{preview ? 'Private preview' : pair}</small><ChevronDown/></summary>
            <p>{description}</p>
          </details>)}</div>
      </section>
      <section id="privacy" className="block trust">
        <div className="eyebrow"><LockKeyhole size={16}/>Privacy</div>
        <h2>Your files stay on your device.</h2>
        <p>The demo runs in your browser. The Windows app works offline.</p>
        <div className="safety">
          <article><WifiOff/><h3>Local processing</h3><p>Your photos and documents stay on your device during conversion.</p></article>
          <article><Files/><h3>Separate copies</h3><p>Keep every original. If a name is taken, Camevo numbers the new copy.</p></article>
          <article><Undo2/><h3>One-step undo</h3><p>Undo sends the new files to the Recycle Bin, even for a whole batch.</p></article>
        </div>
      </section>
      <section id="faq" className="block split">
        <h2>Common questions</h2>
        <div>{questions.map(([title,copy]) => <details key={title}><summary>{title}<ChevronDown/></summary><p>{copy}</p></details>)}</div>
      </section>
      <section className="block closing">
        <h2>Get Camevo for Windows</h2>
        <button className="btn dark" onClick={download}><span className="windows"/>Download for Windows</button>
      </section>
    </main>
    <footer><div className="wrap">
      <div className="footlinks">
        <a href="#how">How it works</a><a href="#features">Formats</a>
        <a href="#faq">FAQ</a>
        <a href="./legal/privacy.html">Privacy</a><a href="./legal/terms.html">Terms</a><a href="./legal/refunds.html">Refunds</a>
        <a href="#top">Back to top <ArrowUp size={16}/></a>
      </div>
      <Brand/>
    </div></footer>
    <dialog ref={dialog} aria-labelledby="download-title">
      <button className="close" aria-label="Close" onClick={() => dialog.current?.close()}><X/></button>
      <h3 id="download-title">Camevo for Windows</h3>
      {available === undefined ? <p>Checking availability…</p> : !available ?
        <p>The Windows preview is unavailable on this site. You can still convert images in the playground.</p> : <>
        <p>This earlier unsigned x64 preview uses our former name, WheelConvt. Some newer features are unavailable in this build.</p>
        <p>Extract the ZIP, then open <strong>WheelConvt.exe</strong>. Keep the extracted files together.</p>
        <a className="btn dark" download href="./WheelConvt-x64.zip"><ArrowDownToLine size={18}/>Download ZIP</a>
      </>}
    </dialog>
  </div>
}

createRoot(document.getElementById('root')!).render(<App/>)
