// What PageAudio.cs plays with. Everything is given to the browser before it is heard, and it plays it on its own audio thread.

/** After a silence the music begins this much later, in seconds, so that the first pieces can come in time. */
const lead = 0.1

export const createAudio = () => {
  // The music comes in pieces at this rate. With another one the browser would convert each by itself, and it would crackle between them.
  const context = new AudioContext({ sampleRate: 44100 })
  const sounds = new Map() // number -> a promise of the sound
  const playing = new Map() // number -> what plays it now
  let isClosed = false
  let around = { number: 0 }
  let pieces = new Set() // the music that isn't over yet
  let end = 0 // when the last of it is

  // A page may only make a noise after the player did something in it.
  const wake = () => { if (context.state === 'suspended') context.resume() }
  for (const event of ['pointerdown', 'pointerup', 'keydown', 'touchend']) window.addEventListener(event, wake, { capture: true })

  const start = (sound, to, loops = false) => {
    const source = new AudioBufferSourceNode(context, { buffer: sound, loop: loops })
    source.connect(to)
    source.start()
    return source
  }

  return {
    addSound: (number, wav) => {
      const sound = context.decodeAudioData(wav.slice().buffer)
      sound.catch(e => console.warn(`Sound ${number} can't be played: ${e.message}`))
      sounds.set(number, sound)
    },
    playSound: number => {
      // They would all come at once later.
      if (context.state !== 'running') return
      sounds.get(number).then(sound => {
        playing.get(number)?.stop()
        const source = start(sound, context.destination)
        playing.set(number, source)
        source.onended = () => { if (playing.get(number) === source) playing.delete(number) }
      }, () => {})
    },
    surroundWith: (number, volume) => {
      if (number !== 0 && number === around.number) {
        around.volume.gain.value = volume
        return
      }
      around.source?.stop()
      around.volume?.disconnect()
      const mine = around = { number }
      if (number === 0) return
      mine.volume = new GainNode(context, { gain: volume })
      mine.volume.connect(context.destination)
      sounds.get(number).then(sound => { if (around === mine) mine.source = start(sound, mine.volume, true) }, () => {})
    },
    musicAhead: () => Math.max(0, end - context.currentTime),
    addMusic: (view, rate) => {
      const samples = new Int16Array(view.slice().buffer)
      const piece = new AudioBuffer({ length: samples.length / 2, numberOfChannels: 2, sampleRate: rate })
      for (const side of [0, 1]) {
        const channel = piece.getChannelData(side)
        for (let i = 0; i < channel.length; i++) channel[i] = samples[2 * i + side] / 32768
      }
      const source = new AudioBufferSourceNode(context, { buffer: piece })
      source.connect(context.destination)
      if (end < context.currentTime) end = context.currentTime + lead
      source.start(end)
      end += piece.duration
      pieces.add(source)
      source.onended = () => pieces.delete(source)
    },
    dropMusic: () => {
      for (const source of pieces) { source.stop(); source.disconnect() }
      pieces = new Set()
      end = 0
    },
    // The state only changes a little later, and closing twice is an error.
    close: () => {
      if (!isClosed) context.close()
      isClosed = true
    },
  }
}
