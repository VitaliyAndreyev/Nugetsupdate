import { render } from 'preact'
import { useEffect, useRef, useState } from 'preact/hooks'
import { request, type State, type Progress, type Update, type Target } from './api'

type Modal = 'settings' | 'targets' | null

function Workspace({ initial }: { initial: State }) {
  const [vm, setState] = useState(initial)
  const [modal, show] = useState<Modal>(null)
  const [error, setError] = useState('')
  const [locked, lock] = useState(false)
  const log = useRef<HTMLPreElement>(null)
  const queue = useRef(Promise.resolve())
  const revision = useRef(0)
  const failedThrough = useRef(0)
  const pendingEdits = useRef(new Map<string, number>())
  const busy = locked || vm.isBusy
  const lines = vm.workflowLogLines.join('\n')

  useEffect(() => {
    if (log.current) log.current.scrollTop = log.current.scrollHeight
  }, [lines])

  useEffect(() => {
    function escape(event: KeyboardEvent) {
      if (event.key === 'Escape') show(null)
    }
    window.addEventListener('keydown', escape)
    return () => window.removeEventListener('keydown', escape)
  }, [])

  // Only one progress request at a time. Discard late replies after completion.
  useEffect(() => {
    if (!locked) return
    let cancelled = false
    let timer: number
    async function poll() {
      try {
        const progress = await request<Progress>('progress')
        if (!cancelled && progress.isBusy) {
          setState(old => ({
            ...old, ...progress,
            projects: old.projects.map((p, i) => ({ ...p, workflowStatus: progress.statuses[i] }))
          }))
        }
      } catch { /* The action request reports failures to the user. */ }
      if (!cancelled) timer = window.setTimeout(poll, 300)
    }
    timer = window.setTimeout(poll, 200)
    return () => { cancelled = true; clearTimeout(timer) }
  }, [locked])

  // Order edits before commands and never replace newer input with an older response.
  function send(name: string, value = '', index = -1, command = false) {
    if (busy) return
    const id = ++revision.current
    const key = name + index
    if (!command) pendingEdits.current.set(key, id)
    if (command) lock(true)
    queue.current = queue.current.then(async () => {
      try {
        // Never run a queued write if an earlier input failed to reach C#.
        if (id <= failedThrough.current) return
        if (!command && pendingEdits.current.get(key) !== id) return
        pendingEdits.current.delete(key)
        const next = await request<State>('action', { name, value, index })
        if (revision.current === id) setState(next)
        if (name === 'save' || name === 'applyTargets') show(null)
      } catch (reason) {
        failedThrough.current = revision.current
        setError(String(reason))
        setState(await request<State>('state'))
      } finally {
        if (command) lock(false)
      }
    }).catch(reason => setError(String(reason)))
  }

  function button(name: string, text: string, primary = false) {
    const native = name === 'open' || name === 'browse'
    return <button class={primary ? 'primary' : ''} disabled={busy || (!native && !vm.enabled.includes(name))}
      onClick={() => send(name, '', -1, true)}>{text}</button>
  }

  function field(name: 'newVersion' | 'commitMessage' | 'tagPattern' | 'msBuild' | 'pattern', label: string) {
    return <input id={name === 'msBuild' ? 'msbuild' : name} aria-label={label} placeholder={label}
      value={vm[name]} disabled={busy} onInput={event => {
        const value = event.currentTarget.value
        setState(old => ({ ...old, [name]: value }))
        send(name, value)
      }} />
  }

  function select(label: string, options: string[], value: string, action: string, index = -1, disabled = false) {
    return <select aria-label={label} value={value} disabled={busy || disabled}
      onChange={event => send(action, event.currentTarget.value, index)}>
      {options.map(option => <option key={option} value={option}>{option}</option>)}
    </select>
  }

  function table(rows: Update[] | Target[], targets = false) {
    const headers = targets ? ['Use','Package','Projects','Current','Target'] :
      ['Use','Project','Package','Current','Latest','Target']
    return <table>
      <thead><tr>{headers.map(text => <th key={text}>{text}</th>)}</tr></thead>
      <tbody>{rows.map((row, i) => {
        const disabled = 'canApply' in row && !row.canApply
        const action = targets ? 'target' : 'row'
        return <tr key={row.packageName}>
          <td><input aria-label={'Use ' + row.packageName} type="checkbox" checked={row.isSelected}
            disabled={busy || disabled} onChange={e => send(action + 'Use', String(e.currentTarget.checked), i)} /></td>
          {'projectName' in row ?
            <><td>{row.projectName}</td><td>{row.packageName}</td><td>{row.currentVersion}</td><td>{row.latestVersion}</td></> :
            <><td>{row.packageName}</td><td title={row.projectNames}>{row.projectCount}</td><td>{row.currentVersions}</td></>}
          <td>{select('Target for ' + row.packageName, row.availableVersions, row.targetVersion, action + 'Version', i, disabled)}</td>
        </tr>
      })}</tbody>
    </table>
  }

  const close = <button disabled={busy} onClick={() => show(null)}>Close</button>
  return <>
    <header inert={!!modal}>
      {button('open', 'Open solution', true)}
      <span class="path" title={vm.solutionPath}>{vm.solutionPath || 'No solution selected'}</span>
      Current version <strong>{vm.solutionVersion}</strong>
      <button disabled={busy} onClick={() => show('settings')}>Settings</button>
    </header>
    <main inert={!!modal}>
      <section class="work">
        <div class="panes">
          <section class="projects">
            <h2>Solution projects <small>{vm.projects.length}</small></h2>
            {vm.projects.map((p, i) => <button key={p.path} class={vm.selected === i ? 'active' : ''}
              title={p.path} disabled={busy} onClick={() => send('project', '', i, true)}>
              <span>{p.displayName}</span><small class={p.workflowStatus}>{p.workflowStatus}</small>
            </button>)}
          </section>
          <section class="grid">
            <h2>NuGet updates · {vm.projects[vm.selected]?.name}</h2>
            {vm.rows.length ? table(vm.rows) : <div class="empty">{busy ? vm.status :
              vm.projects.length ? 'No packages to display. Check updates to scan the solution.' :
              'Open a solution to view its projects.'}</div>}
          </section>
        </div>
        <section class="actions">
          <div>
            {button('check', 'Check updates', true)}
            <button disabled={busy} onClick={() => show('targets')}>Package targets…</button>
            {button('useAll', 'Use all')}{button('clear', 'Clear use')}
          </div>
          <div>
            <b>Solution update</b>
            {button('apply', 'Apply versions', true)}{button('build', 'Build')}
            <label for="newVersion">Version</label>{field('newVersion', 'Version')}
            {button('setVersion', 'Set version')}
          </div>
          <div>
            <b>Git release</b>{field('commitMessage', 'Commit message')}
            {button('commit', 'Commit & push')}{field('tagPattern', 'Tag pattern')}
            <span>{vm.resolvedTagName}</span>{button('tag', 'Create tag & push')}
          </div>
        </section>
      </section>
      <aside>
        <h2>Workflow log {busy && <progress />}</h2>
        <pre ref={log} id="log" title={vm.detailedLogPath}>{lines}</pre>
      </aside>
    </main>
    <footer>{vm.status}</footer>

    {modal && <div class="shade">
      <section role="dialog" aria-modal="true" class="modal">
        {modal === 'settings' ? <>
          <h2>Settings</h2>
          <div class="row"><label for="msbuild">MSBuild.exe</label>
            {field('msBuild', 'MSBuild.exe')}{button('browse', 'Browse')}
          </div>
          <h3>NuGet sources</h3>
          <div class="sources">{vm.sources.map((source, i) =>
            <input key={i} aria-label="Source URL" placeholder="Source URL" value={source} disabled={busy}
              onInput={event => {
                const value = event.currentTarget.value
                setState(old => ({ ...old, sources: old.sources.map((s, j) => i === j ? value : s) }))
                send('source', value, i)
              }} />)}
          </div>
          <div class="row">
            {button('addSource', 'Add source')}{button('removeEmpty', 'Remove empty')}
            {button('save', 'Save', true)}{close}
          </div>
        </> : <>
          <h2>Package targets for the entire solution</h2>
          <p>Each selected version applies to every project referencing that package.</p>
          <div class="row">
            {select('Match', vm.modes, vm.mode, 'mode')}
            {field('pattern', 'Package pattern')}
            {select('Group target', vm.versions, vm.version, 'version')}
            {button('assign', 'Set group target')}
          </div>
          <p>{vm.summary}</p>
          <div class="grid">{table(vm.targets, true)}</div>
          <div class="row">
            {button('latest', 'Latest for all')}{button('clearTargets', 'Clear selection')}
            {button('applyTargets', 'Apply targets', true)}{close}
          </div>
        </>}
      </section>
    </div>}
    {error && <div role="alert">{error} <button onClick={() => setError('')}>Dismiss</button></div>}
  </>
}

request<State>('state').then(initial => {
  document.body.replaceChildren()
  render(<Workspace initial={initial} />, document.body)
}).catch(error => { document.body.textContent = String(error) })
