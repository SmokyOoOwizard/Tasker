import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import { initTheme } from './theme.ts'
import { initSidebarState } from './sidebarState.ts'
import App from './App.tsx'
import { ConfirmProvider, ToastProvider } from './components/Feedback.tsx'

initTheme()
initSidebarState()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ToastProvider>
      <ConfirmProvider>
        <App />
      </ConfirmProvider>
    </ToastProvider>
  </StrictMode>,
)
