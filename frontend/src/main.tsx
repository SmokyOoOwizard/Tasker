import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import { initTheme } from './theme.ts'
import { initSidebarState } from './sidebarState.ts'
import { initRuntimeMode } from './runtime.ts'
import App from './App.tsx'
import { ConfirmProvider, ToastProvider } from './components/Feedback.tsx'

initTheme()
initSidebarState()

// The local/server mode comes from the root health route now, so resolve it
// before App decides whether to show the server login gate.
void initRuntimeMode().finally(() => {
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <ToastProvider>
        <ConfirmProvider>
          <App />
        </ConfirmProvider>
      </ToastProvider>
    </StrictMode>,
  )
})
