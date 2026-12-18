export type AuthStatus = {
  setupRequired: boolean
  authenticated: boolean
  username: string | null
}

export type SystemStatus = {
  version: string
  runtimeVersion: string
  osDescription: string
  architecture: string
  isDocker: boolean
  configFolder: string
  databaseType: string
  databaseVersion: string
  migrationVersion: number
  startTime: string
}

export type HostConfig = { apiKey: string }
