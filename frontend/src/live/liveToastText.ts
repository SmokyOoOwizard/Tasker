import { translateIn, type Language } from '../i18n'
import type { LiveToastMessage, TaskLabel } from './liveMessages'

function taskText(language: Language, task: TaskLabel): string {
  return task.reference ?? translateIn(language, 'toast.quoted', task.title)
}

/** The same wording as the native `LiveToastMessage.text(_:)`. */
export function liveToastText(language: Language, message: LiveToastMessage): string {
  switch (message.type) {
    case 'taskMoved':
      return message.author !== null
        ? translateIn(language, 'toast.moved', message.author, taskText(language, message.task), message.status)
        : translateIn(language, 'toast.movedAnonymous', taskText(language, message.task), message.status)
    case 'taskCreated':
      return message.author !== null
        ? translateIn(language, 'toast.created', message.author, taskText(language, message.task), message.task.title)
        : translateIn(language, 'toast.createdAnonymous', taskText(language, message.task))
    case 'taskRenamed':
      return message.author !== null
        ? translateIn(language, 'toast.renamed', message.author, taskText(language, message.task))
        : translateIn(language, 'toast.renamedAnonymous', taskText(language, message.task))
    case 'taskDeleted':
      return message.author !== null
        ? translateIn(language, 'toast.deleted', message.author, taskText(language, message.task))
        : translateIn(language, 'toast.deletedAnonymous', taskText(language, message.task))
    case 'taskChanged':
      return message.author !== null
        ? translateIn(language, 'toast.changed', message.author, taskText(language, message.task))
        : translateIn(language, 'toast.changedAnonymous', taskText(language, message.task))
    case 'projectCreated':
      return message.author !== null
        ? translateIn(language, 'toast.projectCreated', message.author, message.name)
        : translateIn(language, 'toast.projectCreatedAnonymous', message.name)
    case 'projectRenamed':
      return message.author !== null
        ? translateIn(language, 'toast.projectRenamed', message.author, message.name)
        : translateIn(language, 'toast.projectRenamedAnonymous', message.name)
    case 'projectDeleted':
      return message.author !== null
        ? translateIn(language, 'toast.projectDeleted', message.author, message.name)
        : translateIn(language, 'toast.projectDeletedAnonymous', message.name)
    case 'reconnected':
      return translateIn(language, 'toast.reconnected')
  }
}
