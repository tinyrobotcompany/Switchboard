import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'

/**
 * An agent's message as formatted text (Simon's test of 2026-12-08): bold, code, lists, headings, tables and links.
 * Raw HTML in a message is never rendered, and links open in a new tab.
 */
export function Markdown({ text, document = false }: { text: string; document?: boolean }) {
  return (
    <div className="flex flex-col gap-2.5 leading-relaxed [&_code]:rounded [&_code]:bg-raised [&_code]:px-1 [&_code]:font-mono [&_code]:text-[0.92em] [&_h1]:m-0 [&_h1]:text-base [&_h1]:font-bold [&_h2]:m-0 [&_h2]:text-[15px] [&_h2]:font-bold [&_h3]:m-0 [&_h3]:font-bold [&_ol]:m-0 [&_ol]:list-decimal [&_ol]:pl-6 [&_p]:m-0 [&_pre]:m-0 [&_pre]:overflow-x-auto [&_pre]:rounded-lg [&_pre]:bg-bg [&_pre]:p-3 [&_pre_code]:bg-transparent [&_pre_code]:p-0 [&_table]:border-collapse [&_td]:border [&_td]:border-line [&_td]:px-2.5 [&_td]:py-1 [&_th]:border [&_th]:border-line [&_th]:px-2.5 [&_th]:py-1 [&_th]:text-left [&_ul]:m-0 [&_ul]:list-disc [&_ul]:pl-6">
      <ReactMarkdown
        remarkPlugins={[remarkGfm]}
        components={{
          ...(document ? { img: ({alt}: {alt?: string}) => <span>{alt}</span> } : {}),
          a: ({ href, children }) => document && !/^https?:\/\//i.test(href ?? '') ? <span>{children}</span> : <a href={href} target="_blank" rel="noopener noreferrer" className="text-accent">{children}</a>,
          table: ({ children }) => <div className="overflow-x-auto"><table>{children}</table></div>,
        }}
      >
        {text}
      </ReactMarkdown>
    </div>
  )
}
