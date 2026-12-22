# FCZBroadcaster 3.1.2

## New
- **Lock title** (Live stats, under Send title): keeps your custom "now playing" text, such as your DJ name, on listeners' players. While it is on, songs starting on the decks don't replace it. Untick it to show song titles again. The setting and the text are remembered after a restart. (Requested by DJ Arya.)

## Deck fixes (Normal and Caller mode)
- **Repeat has no gap.** The song loops inside the player instead of stopping, rebuilding the output and starting again. Each repeat is still added to Play history.
- **The timer no longer stops while a song is playing.** It used to show the decoder's position, which runs about 2 seconds ahead, and it stopped as soon as decoding finished. Now it follows what you actually hear, updates 4 times a second, and runs to the true end of the song.
- **Decks no longer freeze when songs change.**
  - A late "song finished" signal from the previous song (from the audio, decoder or stream thread) can no longer stop a song that has just started. Every load, play, repeat, seek and stop now starts a new playback "generation", and older end signals are ignored.
  - In Caller mode while live, the stream thread no longer reads the file position to guess the end of the song. That guess raced with song changes and could mark a new song as finished.
  - When both decks finish close together, the second one now waits its turn instead of being skipped, which used to leave it stopped.
  - The timer no longer switches off the seek guard from a background thread, so two seeks can't run at once.
  - Timer updates are now sent to the screen on the UI thread.
- Loading a song always clears the previous "finished naturally" flag, so a load can't trigger auto-DJ or repeat by mistake.
