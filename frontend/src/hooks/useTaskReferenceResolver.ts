import { useCallback, useEffect, useMemo, useState } from 'react'
import { resolveTaskReferences } from '../reads'
import { findTaskReferences, type TaskReferenceLinkResolver, type TaskReferenceMatch } from '../taskReferences'

const NO_LINKS: ReadonlyMap<string, string> = new Map()

/**
 * Resolves native task references found in the given texts to internal task
 * routes. The references are collected first and fetched in one batched
 * GraphQL request, so MarkdownView can render real router links instead of
 * wiring an async click handler into every mention.
 */
export function useTaskReferenceResolver(
  projectId: string,
  base: string,
  texts: readonly string[],
  prefixes: readonly string[],
  taskSearch = '',
): TaskReferenceLinkResolver {
  const references = useMemo(() => {
    const allowed = new Set(prefixes)
    const unique = new Set<string>()
    for (const text of texts) {
      for (const match of findTaskReferences(text, allowed)) unique.add(match.text)
    }
    return Array.from(unique)
  }, [texts, prefixes])

  const requestKey = `${projectId}\u0000${base}\u0000${taskSearch}\u0000${references.join('\u0000')}`
  const [resolved, setResolved] = useState<{ key: string; paths: ReadonlyMap<string, string> }>({ key: '', paths: NO_LINKS })

  useEffect(() => {
    if (references.length === 0) return
    let cancelled = false
    resolveTaskReferences(projectId, references).then(
      (targets) => {
        if (cancelled) return
        const paths = new Map<string, string>()
        for (const reference of references) {
          const task = targets.get(reference)?.[0]
          if (task) paths.set(reference, `${base}/tasks/${task.id}${taskSearch}`)
        }
        setResolved({ key: requestKey, paths })
      },
      () => {
        if (!cancelled) setResolved({ key: requestKey, paths: NO_LINKS })
      },
    )
    return () => { cancelled = true }
  }, [requestKey, projectId, base, references, taskSearch])

  const paths = references.length > 0 && resolved.key === requestKey ? resolved.paths : NO_LINKS
  return useCallback((match: TaskReferenceMatch) => paths.get(match.text) ?? null, [paths])
}

export default useTaskReferenceResolver
