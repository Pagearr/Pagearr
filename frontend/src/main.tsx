import { QueryCache, QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router'
import { ApiError, urlBase } from './api/client'
import { loadLanguage } from './i18n'
import { authKey } from './features/auth/useAuth'
import '@fontsource/inter/400.css'
import '@fontsource/inter/500.css'
import '@fontsource/inter/600.css'
import '@fontsource/jetbrains-mono/400.css'
import '@fontsource/literata/600.css'
import './styles/global.css'

const queryClient: QueryClient = new QueryClient({
  defaultOptions: {
    queries: {
      retry: (count, error) => !(error instanceof ApiError && error.status < 500) && count < 2,
    },
  },
  // A 401 anywhere means the session ended: re-check auth, which shows the login page.
  queryCache: new QueryCache({
    onError: (error) => {
      if (error instanceof ApiError && error.status === 401) {
        void queryClient.invalidateQueries({ queryKey: authKey })
      }
    },
  }),
})

// Applied before first paint so there is no flash of the wrong theme.
document.documentElement.dataset.theme = localStorage.getItem('pagearr.theme') ?? 'dark'

// The app is loaded after the language, so every module gets translated texts.
await loadLanguage()
const { App } = await import('./app/App')

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter basename={urlBase}>
        <App />
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
)
