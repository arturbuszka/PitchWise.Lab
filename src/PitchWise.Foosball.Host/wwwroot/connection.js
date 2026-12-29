"use strict";

// What both pages need: the Host's state and the button that starts and ends a match.

const RETRY_MS = 1000;      // the Host may be restarted at any time of the evening
const SURE_MS = 4000;       // ending a match takes a second press within this time
const SETTLE_MS = 1500;     // after a match starts or ends, a press meant for the old state does nothing

// Beside this script, so it works under any address and from a page in a subfolder.
const BOARD_URL = new URL("board", document.currentScript.src).href;

const byId = id => document.getElementById(id);

/**
 * Keeps the page connected. Every message is the whole state, so there is nothing to catch up on after a reconnect.
 * show(state, before) gets each new state and the one before it, null after a break; offline() is called when the
 * connection is lost. Returns the connection, for invoke.
 */
function connectBoard(show, offline) {
  let state = null;
  const connection = new signalR.HubConnectionBuilder()
    .withUrl(BOARD_URL)
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: () => RETRY_MS })
    .configureLogging(signalR.LogLevel.Error)
    .build();

  function lost() {
    state = null; // a restarted Host counts its versions from the beginning
    document.body.classList.add("offline");
    offline();
  }

  async function connect() {
    try {
      await connection.start();
    } catch {
      lost();
      setTimeout(connect, RETRY_MS);
    }
  }

  connection.on("state", next => {
    document.body.classList.remove("offline");
    if (state && next.version <= state.version) return; // an older one that came late
    const before = state;
    state = next;
    show(next, before);
  });
  connection.onreconnecting(lost);
  connection.onclose(() => { lost(); setTimeout(connect, RETRY_MS); });
  connect();
  return connection;
}

/** The button that starts a match or, on a second press, ends it. Tell it each state, or null when there is none. */
class MatchButton {
  #button;
  #startText;
  #invoke;
  #phase = null;
  #phaseSince = 0;
  #sureTimer = null;

  constructor(button, startText, invoke) {
    [this.#button, this.#startText, this.#invoke] = [button, startText, invoke];
    // Without the focus, or the next space would press it once more.
    button.addEventListener("click", () => { button.blur(); this.press(); });
  }

  update(state) {
    const phase = state?.phase ?? null;
    if (phase === this.#phase) return;
    // The match ended when saving began: whoever presses now has seen that.
    if (this.#phase !== "saving") this.#phaseSince = performance.now();
    this.#phase = phase;
    this.#reset();
  }

  press() {
    if (this.#button.hidden || performance.now() - this.#phaseSince < SETTLE_MS) return;
    if (this.#phase !== "playing") {
      this.#invoke("Start");
    } else if (this.#sureTimer === null) {
      this.#button.textContent = "Na pewno zakończyć? Naciśnij jeszcze raz";
      this.#button.classList.add("sure");
      this.#sureTimer = setTimeout(() => this.#reset(), SURE_MS);
    } else {
      this.#reset();
      this.#invoke("End");
    }
  }

  #reset() {
    clearTimeout(this.#sureTimer);
    this.#sureTimer = null;
    this.#button.classList.remove("sure");
    this.#button.hidden = [null, "starting", "saving"].includes(this.#phase);
    this.#button.textContent = this.#phase === "playing" ? "Zakończ mecz" : this.#startText;
  }
}
