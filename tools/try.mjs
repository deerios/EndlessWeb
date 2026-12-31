#!/usr/bin/env node
// Goes through the page in a headless Chromium as a player does: opens the folder, chooses the first server, looks at the login and at
// the list again, and loads the page once more. Needs node 22 and chromium. It takes pictures into a folder, to look at.
//
//   node tools/try.mjs <page> <folder of the original> <folder for pictures>
import { spawn } from 'node:child_process'
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

const [page, game, shots] = process.argv.slice(2)
if (!shots) { console.error('node tools/try.mjs <page> <folder of the original> <folder for pictures>'); process.exit(2) }
mkdirSync(shots, { recursive: true })
const sleep = ms => new Promise(done => setTimeout(done, ms))
const profile = mkdtempSync(join(tmpdir(), 'endless-web-'))
const browser = spawn('chromium', ['--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--mute-audio', '--no-first-run',
  '--window-size=1000,700', '--use-angle=gl', '--ignore-gpu-blocklist', 'about:blank'], { stdio: 'ignore' })
let isRight = true
const began = Date.now()
const check = (what, isSo) => { console.log(`${isSo ? 'ok   ' : 'WRONG'} ${((Date.now() - began) / 1000).toFixed(1).padStart(5)} s  ${what}`); isRight &&= isSo; if (!isSo) throw new Error('It stops here.') }
try {
  const portFile = join(profile, 'DevToolsActivePort')
  for (let i = 0; i < 100 && !existsSync(portFile); i++) await sleep(100)
  await sleep(200)
  const list = await (await fetch(`http://127.0.0.1:${readFileSync(portFile, 'utf8').split('\n')[0]}/json/list`)).json()
  const socket = new WebSocket(list.find(one => one.type === 'page').webSocketDebuggerUrl)
  await new Promise(done => { socket.onopen = done })
  const [waiting, sockets] = [new Map(), { opened: [], got: 0, closed: 0 }]
  let count = 0
  socket.onmessage = ({ data }) => {
    const { id, method, params, result, error } = JSON.parse(data)
    if (id) { waiting.get(id)(error ? { error } : result); return }
    if (method === 'Runtime.exceptionThrown') console.log('page:', params.exceptionDetails.exception?.description)
    if (method === 'Runtime.consoleAPICalled' && params.type !== 'log') console.log('page:', params.args.map(one => one.value ?? one.description).join(' ').slice(0, 600))
    if (method === 'Network.webSocketCreated') sockets.opened.push(params.url)
    if (method === 'Network.webSocketFrameReceived') sockets.got++
    if (method === 'Network.webSocketClosed') sockets.closed++
  }
  const send = (method, params = {}) => new Promise(done => { waiting.set(++count, done); socket.send(JSON.stringify({ id: count, method, params })) })
  const evaluate = async expression => (await send('Runtime.evaluate', { expression, returnByValue: true })).result?.value
  const until = async (expression, seconds) => {
    for (const end = Date.now() + seconds * 1000; Date.now() < end; await sleep(100)) if (await evaluate(expression)) return true
    return false
  }
  const shot = async name => writeFileSync(join(shots, `${name}.png`), Buffer.from((await send('Page.captureScreenshot')).data, 'base64'))
  const move = (x, y) => send('Input.dispatchMouseEvent', { type: 'mouseMoved', x, y })
  const click = async (x, y) => {
    await move(x, y); await sleep(100)
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', x, y, button: 'left', clickCount: 1 }); await sleep(100)
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x, y, button: 'left', clickCount: 1 }); await sleep(300)
  }
  const press = async key => {
    const about = { key, code: key, windowsVirtualKeyCode: { Enter: 13, Escape: 27 }[key] }
    for (const type of ['keyDown', 'keyUp']) { await send('Input.dispatchKeyEvent', { type, ...about }); await sleep(100) }
    await sleep(300)
  }
  const isPlaying = `document.getElementById('cover').hidden`
  const status = () => evaluate(`document.getElementById('status').textContent + document.getElementById('problem').textContent`)
  for (const domain of ['Page', 'Runtime', 'Network', 'DOM']) await send(`${domain}.enable`)
  // The game is 640x480 and fills this exactly, so that its buttons are where they are in the original.
  await send('Emulation.setDeviceMetricsOverride', { width: 640, height: 480, deviceScaleFactor: 1, mobile: false })

  await send('Page.navigate', { url: page })
  check('the page asks for the folder', await until(`document.getElementById('welcome')?.hidden === false`, 20))
  await shot('1-welcome')
  const give = async folder => {
    const { root } = await send('DOM.getDocument')
    const { nodeId } = await send('DOM.querySelector', { nodeId: root.nodeId, selector: '#folder' })
    const { error } = await send('DOM.setFileInputFiles', { nodeId, files: [folder] })
    if (error) console.log(error.message)
  }
  await give(join(game, 'help'))
  check('a wrong folder is said to be one', await until(`document.getElementById('problem').textContent.includes("isn't in that folder")`, 10))
  await give(game)
  const shows = await until(isPlaying, 30)
  if (!shows) console.log(await status())
  check('with the right one the title shows', shows)
  await sleep(1500)
  await shot('2-list')
  await click(115, 340)
  await sleep(500)
  await press('Escape')
  check('without a server the list stays, and the title behind it hears nothing', sockets.opened.length === 0)
  await shot('3-still-list')
  await press('Enter')
  await shot('4-warning')
  await press('Enter')
  await sleep(1500)
  await shot('5-title')
  await click(115, 340)
  await sleep(3000)
  await shot('6-login')
  check(`the relay leads to the server: ${sockets.opened.join(' ')}`, sockets.opened.length === 1 && sockets.got > 0)
  await click(115, 420)
  await sleep(1000)
  await shot('7-choose-server')
  await press('Escape')
  await sleep(300)
  await move(115, 420)
  await sleep(300)
  await shot('8-closed-again')
  check('looking at the list leaves the connection alone', sockets.closed === 0)
  await send('Page.navigate', { url: 'about:blank' })
  await send('Page.navigate', { url: page })
  check('the next time the page asks again, and offers the files of the last time', await until(`document.getElementById('last')?.hidden === false`, 20))
  await shot('9-next-time')
  await evaluate(`document.getElementById('last').click()`)
  check('one click is enough', await until(isPlaying, 40))
  await sleep(1500)
  await shot('10-title-with-server')
} catch (e) {
  console.error(e)
  isRight = false
} finally {
  browser.kill()
  await sleep(1500)
  rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 })
}
process.exit(isRight ? 0 : 1)
