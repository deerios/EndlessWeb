// The player's copy of the original. The page reads it from the folder they open, and keeps a copy in the browser for the next time.

const folders = ['gfx', 'sfx', 'mfx', 'jbox', 'data', 'help'] // only what the client reads, and not the original's program or settings
const needed = ['gfx/gfx001.egf', 'gfx/gfx002.egf']

const open = () => new Promise((done, fail) => {
  const asking = indexedDB.open('endlessweb', 1)
  asking.onupgradeneeded = () => asking.result.createObjectStore('files')
  asking.onsuccess = () => done(asking.result)
  asking.onerror = () => fail(asking.error)
})

const inStore = async (mode, use) => {
  const database = await open()
  try {
    return await new Promise((done, fail) => {
      const work = database.transaction('files', mode)
      const asked = use(work.objectStore('files'))
      work.oncomplete = () => done(asked?.result)
      work.onabort = work.onerror = () => fail(work.error)
    })
  } finally {
    database.close()
  }
}

/** The files of the last time, as a map from "gfx/gfx001.egf" to its bytes. Null when there are none. */
export const kept = async () => {
  try {
    const files = new Map(await inStore('readonly', store => store.get('all')) ?? [])
    return needed.every(name => files.has(name)) ? files : null
  } catch (e) {
    console.warn(`The browser gives no kept files: ${e.message}`)
    return null
  }
}

/** All at once, so that there are never only some of them. */
export const keep = async files => {
  try {
    await inStore('readwrite', store => { store.put([...files], 'all') })
    await navigator.storage?.persist?.()
  } catch (e) {
    console.warn(`The browser doesn't keep the files, so the folder has to be opened each time: ${e.message}`)
  }
}

/**
 * Finds the original among all files of a folder, also when it lies deeper or its names have capital letters.
 * @throws {Error} with words for the player
 */
export const read = async chosen => {
  const all = [...chosen].map(file => ({ file, path: file.webkitRelativePath || file.name }))
  const first = all.map(one => one.path.toLowerCase()).filter(path => /(^|\/)gfx\/gfx001\.egf$/.test(path)).sort((a, b) => a.length - b.length)[0]
  if (first === undefined) throw new Error('The original client isn\'t in that folder. Open the one that has the folder "gfx" in it, with files such as gfx001.egf.')
  const root = first.slice(0, -needed[0].length)
  const wanted = all.map(({ file, path }) => ({ file, name: path.toLowerCase().slice(root.length), isInside: path.toLowerCase().startsWith(root) }))
    .filter(({ name, isInside }) => isInside && name.split('/').length === 2 && folders.includes(name.split('/')[0]))
  const files = new Map(await Promise.all(wanted.map(async ({ file, name }) => [name, new Uint8Array(await file.arrayBuffer())])))
  const isWhole = needed.every(name => files.has(name) && files.get(name)[0] === 0x4D && files.get(name)[1] === 0x5A)
  if (!isWhole) throw new Error('The pictures in that folder can\'t be used. They have to be those of the original client, version 28.')
  return files
}
