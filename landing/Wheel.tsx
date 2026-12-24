import { useId, type Ref } from 'react'

// Mirrors WheelWindow.Sector and ToolWheelLayout in the Windows client.
// Angles run clockwise from 12 o'clock. All coordinates use the 280-unit visible disc.
function point(radius: number, angle: number) {
  return [140 + radius * Math.sin(angle), 140 - radius * Math.cos(angle)]
}

function sector(angle: number, sweep: number, inner: number, outer: number, gap: number) {
  const start = angle - sweep / 2 + gap
  const end = angle + sweep / 2 - gap
  const corner = Math.min(11, (end - start) * inner / 4)
  const a = point(outer, start + corner / outer)
  return [
    'M', a,
    'A', outer, outer, 0, 0, 1, point(outer, end - corner / outer),
    'Q', point(outer, end), point(outer - corner, end),
    'L', point(inner + corner, end),
    'Q', point(inner, end), point(inner, end - corner / inner),
    'A', inner, inner, 0, 0, 0, point(inner, start + corner / inner),
    'Q', point(inner, start), point(inner + corner, start),
    'L', point(outer - corner, start),
    'Q', point(outer, start), a, 'Z'
  ].join(' ')
}

const glyphs: Record<string, string> = {
  Compress: 'M3 3L9 9M3 9H9V3M21 21L15 15M21 15H15V21',
  Resize: 'M3 9V3H9M3 3L10 10M21 15V21H15M21 21L14 14',
  Crop: 'M6 2V18H22M2 6H18V22',
  'Rotate / Flip': 'M3 4V10H9M3 10A9 9 0 1 1 5 18',
  'Strip metadata': 'M3 3L21 21M6 6Q1 11 12 22L16 18M10 3Q21 1 18 13',
  Share: 'M12 15V2M7 7L12 2L17 7M4 11V20Q4 22 6 22H18Q20 22 20 20V11',
  Float: 'M2 7L12 2L22 7L12 12Z M2 12L12 17L22 12 M2 17L12 22L22 17',
  Copy: 'M10 9H20Q22 9 22 11V20Q22 22 20 22H10Q8 22 8 20V11Q8 9 10 9Z M5 15H4Q2 15 2 13V4Q2 2 4 2H13Q15 2 15 4V6',
  Move: 'M2 6H10L13 9H22V21H2Z M7 15H17M14 12L17 15L14 18',
  'Copy Path': 'M9 15L15 9M8 11L5 14A4 4 0 0 0 11 20L14 17M16 13L19 10A4 4 0 0 0 13 4L10 7',
  Terminal: 'M4 5L11 12L4 19M13 19H21'
}
const colors = ['#428bf6', '#ff692a', '#17ac81', '#ed5357', '#9669e7', '#e99a20']

type Props = {
  title: string
  labels: readonly string[]
  active: number
  hub: string
  onSelect: (index: number) => void
  onPreview?: (index?: number) => void
  firstChoice?: Ref<HTMLButtonElement>
  presets?: readonly string[]
  preset?: string
  onPreset?: (label: string) => void
}

export function Wheel({ title, labels, active, hub, onSelect, onPreview, firstChoice, presets, preset, onPreset }: Props) {
  const id = useId()
  const sweep = 2 * Math.PI / labels.length
  const presetSweep = Math.min(Math.PI / 3, 5 * Math.PI / 3 / (presets?.length || 1))

  function segment(label: string, index: number, outerRing: boolean) {
    const angle = outerRing && presets
      ? active * sweep + (index - (presets.length - 1) / 2) * presetSweep
      : index * sweep
    const inner = outerRing ? 108 : presets ? 56 : 54
    const outer = presets && !outerRing ? 104 : 135.5
    const path = sector(angle, outerRing ? presetSweep : sweep, inner, outer, outerRing ? .01 : presets ? .014 : .011)
    const [x, y] = point((inner + outer) / 2, angle)
    const rotation = outerRing ? angle - Math.round(angle / Math.PI) * Math.PI : 0
    const selected = outerRing ? preset === label : active === index
    const gradient = id + (outerRing ? 'preset' : 'item') + index
    const choose = () => outerRing ? onPreset?.(label) : onSelect(index)
    const glyph = glyphs[label]
    return <button key={gradient} aria-pressed={selected} data-format={onPreview ? label : undefined}
      className={outerRing ? 'preset' : undefined}
      ref={!outerRing && index === 0 ? firstChoice : undefined}
      onMouseEnter={onPreview ? () => onPreview(index) : choose}
      onMouseLeave={onPreview ? () => onPreview() : undefined}
      onClick={choose}>
      <svg viewBox="0 0 280 280" aria-hidden>
        <defs>
          <linearGradient id={gradient} x2="0%" y2="100%">
            <stop stopColor="#f7f8f9"/><stop offset="1" stopColor="#e9ecee"/>
          </linearGradient>
        </defs>
        <path d={path} fill={'url(#' + gradient + ')'}/>
      </svg>
      <span style={{ left: x / 2.8 + '%', top: y / 2.8 + '%', transform: 'translate(-50%,-50%) rotate(' + rotation + 'rad)' }}>
        {glyph && <svg viewBox="0 0 24 24" stroke={selected ? 'white' : colors[index]} aria-hidden><path d={glyph}/></svg>}
        {label}
      </span>
    </button>
  }

  return <div className={'wheel' + (presets ? ' tools' : '')} role="group" aria-label={title}>
    {labels.map((label, i) => segment(label, i, false))}
    {presets?.map((label, i) => segment(label, i, true))}
    <div className="hub">{hub}</div>
  </div>
}
