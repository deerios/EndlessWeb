import { dotnet } from './_framework/dotnet.js'
import { createAudio } from './audio.js'
import * as files from './files.js'

const element = id => document.getElementById(id)
const [canvas, cover, welcome, status, problem] = ['canvas', 'cover', 'welcome', 'status', 'problem'].map(element)
const mistakeKey = 'endlessweb.mistake'

const say = words => {
  status.textContent = words
  cover.hidden = words === '' && welcome.hidden
}

// A browser can refuse to store anything, or be full. The game goes on with what is set now, and tries to save again later.
let hasWarned = false
const tryStorage = use => {
  try {
    return use()
  } catch (e) {
    if (!hasWarned) console.warn(`The browser doesn't keep the settings: ${e.message}`)
    hasWarned = true
    return undefined
  }
}

/** Asks for the folder until it is the right one. */
const choose = (last, mistake) => new Promise(done => {
  welcome.hidden = false
  problem.textContent = mistake
  say('')
  const finish = found => {
    welcome.hidden = true
    done(found)
  }
  element('last').hidden = !last
  element('last').onclick = () => finish(last)
  element('open').onclick = () => element('folder').click()
  element('folder').onchange = async event => {
    const chosen = [...event.target.files]
    // So that the same folder can be chosen again.
    event.target.value = ''
    if (chosen.length === 0) return
    welcome.hidden = true
    say('Reading the files…')
    try {
      const found = await files.read(chosen)
      say('Keeping a copy for the next time…')
      await files.keep(found)
      finish(found)
    } catch (e) {
      welcome.hidden = false
      problem.textContent = e.message
      say('')
    }
  }
})

/** The page begins anew, and says what was wrong. */
const fail = words => {
  tryStorage(() => sessionStorage.setItem(mistakeKey, words))
  location.reload()
}

const get = async url => {
  const answer = await fetch(url)
  if (!answer.ok) throw new Error(`${url} can't be loaded (${answer.status}).`)
  return answer
}
const bytes = async url => new Uint8Array(await (await get(url)).arrayBuffer())

const start = async () => {
  const mistake = tryStorage(() => sessionStorage.getItem(mistakeKey)) ?? null
  tryStorage(() => sessionStorage.removeItem(mistakeKey))

  // While the player looks for the folder, all else is loaded.
  let progress = ''
  const loading = Promise.all([
    dotnet.withModuleConfig({
      onDownloadResourceProgress: (loaded, total) => {
        progress = `Loading, ${Math.round(100 * loaded / Math.max(total, 1))} %`
        if (welcome.hidden && status.textContent.startsWith('Loading')) say(progress)
      },
    }).create(),
    get('site.json').then(answer => answer.json()).then(async site =>
      ({ ...site, files: await Promise.all(site.files.map(async ({ at, url }) => [at, await bytes(url)])) })),
  ])
  loading.catch(() => {}) // it is waited for below

  const last = await files.kept()
  const game = await choose(last, mistake ?? '')
  say(progress || 'Loading…')
  const [{ getAssemblyExports, getConfig, runMain, setModuleImports, Module }, site] = await loading
  const put = (path, content) => {
    Module.FS.mkdirTree(path.slice(0, path.lastIndexOf('/')) || '/')
    Module.FS.writeFile(path, content, { canOwn: true })
  }
  for (const [path, content] of site.files) put(path, content)
  for (const [name, content] of game) put(`/game/${name}`, content)

  // The sounds of the instruments come as FLAC, half as large, and go back into the middle of their file.
  const loadInstruments = async () => {
    const [head, sounds, tail] = await Promise.all(['head', 'flac', 'tail'].map(part => bytes(`instruments/instruments.${part}`)))
    const wave = (await new OfflineAudioContext(1, 1, 44100).decodeAudioData(sounds.buffer)).getChannelData(0)
    const whole = new Uint8Array(head.length + wave.length * 2 + tail.length)
    whole.set(head)
    const samples = new Int16Array(wave.length)
    for (let i = 0; i < wave.length; i++) samples[i] = Math.max(-32768, Math.min(32767, Math.round(wave[i] * 32768)))
    whole.set(new Uint8Array(samples.buffer), head.length)
    whole.set(tail, head.length + wave.length * 2)
    put('/instruments.sf2', whole)
  }
  const instruments = loadInstruments().catch(e => console.warn(`There is no music: ${e.message}`))

  Module.canvas = canvas
  let audio
  setModuleImports('audio.js', Object.fromEntries(['addSound', 'playSound', 'surroundWith', 'musicAhead', 'addMusic', 'dropMusic', 'close']
    .map(name => [name, (...said) => audio[name](...said)])))
  setModuleImports('main.js', {
    relay: () => site.relay,
    say,
    fail,
    loadInstruments: () => instruments,
    newAudio: () => { audio = createAudio() },
    kept: key => tryStorage(() => localStorage.getItem(key)) ?? null,
    keep: (key, value) => tryStorage(() => { localStorage.setItem(key, value); return true }) ?? false,
  })

  canvas.addEventListener('contextmenu', event => event.preventDefault())
  // These belong to the game: otherwise F5 loads the page again, F3 searches and Tab goes elsewhere.
  window.addEventListener('keydown', event => {
    if (/^F([1-9]|1[0-2])$|^Tab$|^Backspace$|^Arrow/.test(event.key)) event.preventDefault()
  }, { capture: true })

  const { Program } = await getAssemblyExports(getConfig().mainAssemblyName)
  await runMain()
  canvas.focus()
  const frame = () => {
    try {
      if (Program.Frame(window.innerWidth, window.innerHeight)) requestAnimationFrame(frame)
    } catch (e) {
      audio?.close()
      say(`The game has stopped. Load the page again to play.\n${e.message}`)
      throw e
    }
  }
  frame()
}

start().catch(e => {
  console.error(e)
  welcome.hidden = true
  say(`The page has stopped: ${e.message}`)
})
