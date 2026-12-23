import { Fragment, type ReactNode } from 'react'

type Block =
  | { kind: 'heading'; level: number; text: string }
  | { kind: 'paragraph'; text: string }
  | { kind: 'list'; marker: string; level: number; text: string }
  | { kind: 'quote'; text: string }
  | { kind: 'code'; text: string }
  | { kind: 'rule' }
  | { kind: 'table'; header: string[]; rows: string[][] }

function splitRow(line: string): string[] {
  let text = line.trim()
  if (text.startsWith('|')) text = text.slice(1)
  if (text.endsWith('|') && !text.endsWith('\\|')) text = text.slice(0, -1)
  return text.split('|').map((cell) => cell.trim())
}

function listItem(line: string): { marker: string; level: number; text: string } | null {
  let spaces = 0
  for (const char of line) {
    if (char === ' ') spaces += 1
    else if (char === '\t') spaces += 4
    else break
  }
  const rest = line.trim()
  const level = Math.min(Math.floor(spaces / 2), 4)
  for (const bullet of ['- ', '* ', '+ ']) {
    if (rest.startsWith(bullet)) {
      const text = rest.slice(2)
      if (text.startsWith('[ ] ')) return { marker: '☐', level, text: text.slice(4) }
      if (text.toLowerCase().startsWith('[x] ')) return { marker: '☑', level, text: text.slice(4) }
      return { marker: '•', level, text }
    }
  }
  const ordered = /^(\d+)\.\s+(.*)$/.exec(rest)
  if (ordered) return { marker: `${ordered[1]}.`, level, text: ordered[2] }
  return null
}

function parseBlocks(source: string): Block[] {
  const lines = source.replace(/\r\n/g, '\n').split('\n')
  const blocks: Block[] = []
  let paragraph: string[] = []
  let quote: string[] = []
  const flushParagraph = () => {
    if (paragraph.length > 0) blocks.push({ kind: 'paragraph', text: paragraph.join('\n') })
    paragraph = []
  }
  const flushQuote = () => {
    if (quote.length > 0) blocks.push({ kind: 'quote', text: quote.join('\n') })
    quote = []
  }
  let index = 0
  while (index < lines.length) {
    const line = lines[index]
    const trimmed = line.trim()
    if (trimmed.startsWith('```') || trimmed.startsWith('~~~')) {
      flushParagraph()
      flushQuote()
      const fence = trimmed.slice(0, 3)
      const code: string[] = []
      index += 1
      while (index < lines.length && !lines[index].trim().startsWith(fence)) {
        code.push(lines[index])
        index += 1
      }
      blocks.push({ kind: 'code', text: code.join('\n') })
      index += 1
      continue
    }
    const nextTrimmed = index + 1 < lines.length ? lines[index + 1].trim() : ''
    if (trimmed.includes('|') && /^:?-+:?(\s*\|?\s*:?-+:?)+$/.test(nextTrimmed)) {
      flushParagraph()
      flushQuote()
      const header = splitRow(trimmed)
      const rows: string[][] = []
      index += 2
      while (index < lines.length && lines[index].trim().includes('|') && lines[index].trim() !== '') {
        const row = splitRow(lines[index])
        rows.push(Array.from({ length: header.length }, (_, i) => row[i] ?? ''))
        index += 1
      }
      blocks.push({ kind: 'table', header, rows })
      continue
    }
    const headingMatch = /^(#{1,6})\s+(.*)$/.exec(trimmed)
    if (headingMatch) {
      flushParagraph()
      flushQuote()
      blocks.push({ kind: 'heading', level: headingMatch[1].length, text: headingMatch[2].trim() })
    } else if (/^[-*_]{3,}$/.test(trimmed.replaceAll(' ', ''))) {
      flushParagraph()
      flushQuote()
      blocks.push({ kind: 'rule' })
    } else if (trimmed.startsWith('>')) {
      flushParagraph()
      quote.push(trimmed.slice(1).trim())
    } else {
      const item = listItem(line)
      if (item) {
        const { marker, level, text } = item
        flushParagraph()
        flushQuote()
        blocks.push({ kind: 'list', marker, level, text })
      } else if (trimmed === '') {
        flushParagraph()
        flushQuote()
      } else {
        flushQuote()
        paragraph.push(trimmed)
      }
    }
    index += 1
  }
  flushParagraph()
  flushQuote()
  return blocks
}

function inline(text: string): ReactNode[] {
  const pattern = /(`[^`]+`|\*\*[^*]+\*\*|__[^_]+__|\*[^*\n]+\*|_[^_\n]+_|~~[^~]+~~|\[[^\]]+\]\([^)]+\))/g
  const nodes: ReactNode[] = []
  let cursor = 0
  let match: RegExpExecArray | null
  let key = 0
  while ((match = pattern.exec(text)) !== null) {
    if (match.index > cursor) nodes.push(text.slice(cursor, match.index))
    const token = match[0]
    const tokenKey = key++
    if (token.startsWith('`')) nodes.push(<code key={tokenKey}>{token.slice(1, -1)}</code>)
    else if (token.startsWith('**') || token.startsWith('__')) nodes.push(<strong key={tokenKey}>{inline(token.slice(2, -2))}</strong>)
    else if (token.startsWith('~~')) nodes.push(<del key={tokenKey}>{inline(token.slice(2, -2))}</del>)
    else if (token.startsWith('[')) {
      const link = /^\[([^\]]+)\]\(([^)]+)\)$/.exec(token)
      if (link) nodes.push(<a key={tokenKey} href={link[2]} target="_blank" rel="noreferrer">{inline(link[1])}</a>)
      else nodes.push(token)
    } else nodes.push(<em key={tokenKey}>{inline(token.slice(1, -1))}</em>)
    cursor = match.index + token.length
  }
  if (cursor < text.length) nodes.push(text.slice(cursor))
  return nodes
}

function TableBlock({ header, rows }: { header: string[]; rows: string[][] }) {
  return (
    <div className="task-md-table-wrap">
      <table className="task-md-table">
        <thead>
          <tr>{header.map((cell, index) => <th key={index}>{inline(cell)}</th>)}</tr>
        </thead>
        <tbody>
          {rows.map((row, rowIndex) => (
            <tr key={rowIndex}>{row.map((cell, index) => <td key={index}>{inline(cell)}</td>)}</tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function MarkdownView({ text }: { text: string }) {
  const blocks = parseBlocks(text)
  return (
    <div className="task-markdown">
      {blocks.map((block, index) => {
        if (block.kind === 'heading') {
          const Tag = `h${Math.min(6, block.level + 2)}` as 'h3' | 'h4' | 'h5' | 'h6'
          return <Tag key={index} className={`task-md-heading task-md-heading-${Math.min(block.level, 3)}`}>{inline(block.text)}</Tag>
        }
        if (block.kind === 'paragraph') return <p key={index}>{inline(block.text)}</p>
        if (block.kind === 'list') {
          return (
            <div key={index} className="task-md-list-item" style={{ paddingLeft: block.level * 16 + 4 }}>
              <span className="task-md-marker">{block.marker}</span>
              <span>{inline(block.text)}</span>
            </div>
          )
        }
        if (block.kind === 'quote') return <blockquote key={index}>{inline(block.text)}</blockquote>
        if (block.kind === 'code') return <pre key={index}><code>{block.text}</code></pre>
        if (block.kind === 'rule') return <hr key={index} />
        if (block.kind === 'table') return <TableBlock key={index} header={block.header} rows={block.rows} />
        return <Fragment key={index} />
      })}
    </div>
  )
}

export default MarkdownView
