"use strict";

// The replay of a goal over the whole TV page. Whatever goes wrong with the video, the board stays as it is: the picture
// is shown only once it runs, and never for longer than it should take.

const REPLAY_START_MS = 3000;   // a video that does not run by then is given up
const REPLAY_SPARE_MS = 1500;   // on top of its length, before one that got stuck is taken away

class GoalReplayer {
  #screen;
  #video;
  #listening = null;    // ends the listeners of the replay being played; null when there is none
  #deadline = null;

  constructor(screen, video) {
    [this.#screen, this.#video] = [screen, video];
    screen.addEventListener("click", () => this.stop()); // it covers the button
  }

  /** Each state and the one before it. Without one before, the page has just connected and the replay is an old one. */
  update(state, before) {
    if (!state.replay) this.stop();
    else if (before && state.replay.url !== before.replay?.url) this.#play(state.replay);
  }

  stop() {
    if (!this.#listening) return;
    this.#listening.abort();
    this.#listening = null;
    clearTimeout(this.#deadline);
    this.#screen.classList.remove("on");
    this.#video.pause();
    this.#video.removeAttribute("src"); // lets go of the file and of a download still running
    this.#video.load();
  }

  #play({ url, from, to, speed }) {
    this.stop();
    const video = this.#video;
    this.#listening = new AbortController();
    const { signal } = this.#listening;
    const on = (event, action, once = false) => video.addEventListener(event, action, { signal, once });
    const giveUpAfter = ms => {
      clearTimeout(this.#deadline);
      this.#deadline = setTimeout(() => this.stop(), ms);
    };

    on("loadedmetadata", () => { video.playbackRate = speed; video.currentTime = from; }, true);
    // A refused play() needs nothing more: the deadline ends it.
    on("seeked", () => video.play().catch(() => {}), true);
    on("playing", () => {
      this.#screen.classList.add("on");
      giveUpAfter((to - from) / speed * 1000 + REPLAY_SPARE_MS);
    }, true);
    on("timeupdate", () => { if (video.currentTime >= to) this.stop(); });
    on("ended", () => this.stop());
    on("error", () => this.stop());
    giveUpAfter(REPLAY_START_MS);
    video.src = url;
  }
}
