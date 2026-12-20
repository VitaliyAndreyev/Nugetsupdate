export interface Package {
  packageName: string
  availableVersions: string[]
  targetVersion: string
  isSelected: boolean
}

export interface Update extends Package {
  projectName: string
  currentVersion: string
  latestVersion: string
  canApply: boolean
}

export interface Target extends Package {
  projectCount: number
  projectNames: string
  currentVersions: string
}

export interface State {
  solutionPath: string
  solutionVersion: string
  newVersion: string
  commitMessage: string
  tagPattern: string
  resolvedTagName: string
  status: string
  isBusy: boolean
  detailedLogPath: string
  workflowLogLines: string[]
  projects: { name: string, displayName: string, path: string, workflowStatus: string }[]
  selected: number
  rows: Update[]
  msBuild: string
  sources: string[]
  modes: string[]
  mode: string
  pattern: string
  versions: string[]
  version: string
  summary: string
  targets: Target[]
  enabled: string[]
}

export type Progress = Pick<State, 'status' | 'isBusy' | 'workflowLogLines'> & { statuses: string[] }

export async function request<T>(route: string, action?: object): Promise<T> {
  const response = await fetch('api/' + route, action && {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(action)
  })
  if (!response.ok) throw new Error(await response.json().catch(() => response.statusText))
  return response.json()
}
