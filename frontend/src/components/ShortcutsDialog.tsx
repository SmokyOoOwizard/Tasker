import { Dialog } from './Feedback.tsx'
import { useT, type StringKey } from '../i18n'
import '../styles/shortcuts.css'

type Row = { title: StringKey; keys: string[] }
type Group = { title: StringKey; rows: Row[] }

const groups: Group[] = [
  {
    title: 'shortcuts.groupGo',
    rows: [
      { title: 'palette.title', keys: ['⌘', 'K'] },
      { title: 'taskList.title', keys: ['⌘', '1'] },
      { title: 'web.nav.boards', keys: ['⌘', '2'] },
      { title: 'web.nav.settings', keys: ['⌘', '3'] },
      { title: 'section.admin', keys: ['⌘', '4'] },
      { title: 'sidebar.hide', keys: ['⌘', '0'] },
      { title: 'sidebar.hide', keys: ['⌘', '\\'] },
    ],
  },
  {
    title: 'shortcuts.groupTask',
    rows: [
      { title: 'task.changeStatus', keys: ['⌥', '⌘', 'S'] },
      { title: 'task.link', keys: ['⌘', 'L'] },
      { title: 'task.setParent', keys: ['⌥', '⌘', 'P'] },
      { title: 'task.copyKey', keys: ['⌥', '⌘', 'C'] },
      { title: 'web.task.copyLink', keys: ['⇧', '⌘', 'C'] },
    ],
  },
  {
    title: 'shortcuts.groupView',
    rows: [
      { title: 'taskList.view.groups', keys: ['⌥', '⌘', '1'] },
      { title: 'taskList.view.flat', keys: ['⌥', '⌘', '2'] },
      { title: 'taskList.view.tree', keys: ['⌥', '⌘', '3'] },
      { title: 'board.edit', keys: ['⌥', '⌘', 'E'] },
      { title: 'query.label', keys: ['/'] },
    ],
  },
  {
    title: 'shortcuts.groupList',
    rows: [
      { title: 'shortcuts.listMove', keys: ['J', 'K'] },
      { title: 'shortcuts.listPeek', keys: ['Space'] },
      { title: 'shortcuts.listOpen', keys: ['↵'] },
      { title: 'shortcuts.listStatus', keys: ['S'] },
      { title: 'shortcuts.escape', keys: ['Esc'] },
    ],
  },
  {
    title: 'shortcuts.groupFile',
    rows: [
      { title: 'taskCreate.action', keys: ['⌘', 'N'] },
      { title: 'palette.newBoard', keys: ['⌥', '⌘', 'N'] },
      { title: 'tab.new', keys: ['⌘', 'T'] },
      { title: 'workspace.closeTab', keys: ['⌘', 'W'] },
    ],
  },
  {
    title: 'shortcuts.groupHelp',
    rows: [
      { title: 'shortcuts.openHelp', keys: ['⌘', '?'] },
      { title: 'palette.shortcuts', keys: ['?'] },
      { title: 'palette.shortcuts', keys: ['⌥', '⌘', '/'] },
    ],
  },
]

function ShortcutsDialog({ onClose }: { onClose: () => void }) {
  const t = useT()
  return (
    <Dialog
      open
      title={t('shortcuts.title')}
      onClose={onClose}
      wide
      footer={<button type="button" className="button button-primary" onClick={onClose}>{t('shortcuts.close')}</button>}
    >
      <div className="shortcuts-groups">
        {groups.map((group) => (
          <section key={group.title} className="shortcuts-group">
            <h3>{t(group.title)}</h3>
            <div className="shortcuts-rows">
              {group.rows.map((row) => (
                <div key={`${row.title}:${row.keys.join(' ')}`} className="shortcuts-row">
                  <span>{t(row.title)}</span>
                  <span className="shortcuts-keys">
                    {row.keys.map((key) => <kbd key={key}>{key}</kbd>)}
                  </span>
                </div>
              ))}
            </div>
          </section>
        ))}
      </div>
    </Dialog>
  )
}

export default ShortcutsDialog
