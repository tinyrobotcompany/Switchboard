/**
 * A short, soft two-note chime made in the browser (no sound file to serve), for an agent that needs Simon.
 * Quiet on purpose; nothing happens where the browser has no Web Audio.
 */
export function playChime() {
  const Context = window.AudioContext ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext
  if (!Context) return
  try {
    const audio = new Context()
    const start = audio.currentTime
    for (const [at, frequency] of [[0, 660], [0.14, 880]] as const) {
      const tone = audio.createOscillator()
      const volume = audio.createGain()
      tone.type = 'sine'
      tone.frequency.value = frequency
      volume.gain.setValueAtTime(0.0001, start + at)
      volume.gain.exponentialRampToValueAtTime(0.12, start + at + 0.02)
      volume.gain.exponentialRampToValueAtTime(0.0001, start + at + 0.35)
      tone.connect(volume).connect(audio.destination)
      tone.start(start + at)
      tone.stop(start + at + 0.4)
    }
    setTimeout(() => void audio.close(), 1000)
  } catch {
    // The browser refused to make a sound (for example before any click on the page): the title still counts.
  }
}
