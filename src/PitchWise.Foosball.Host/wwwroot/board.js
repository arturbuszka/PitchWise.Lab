"use strict";

// The TV page. Every message is the whole state, so there is nothing to catch up on after a reconnect.

const RETRY_MS = 1000;      // the Host may be restarted at any time of the evening
const SURE_MS = 4000;       // ending a match takes a second press within this time
const SETTLE_MS = 1500;     // after a match starts or ends, a press meant for the old state does nothing

const byId = id => document.getElementById(id);
const button = byId("button");
let state = null;
let phaseSince = 0;
let sureTimer = null;

function kmhInto(element, shot) {
  element.className = "kmh" + (shot ? " " + shot.side : "");
  element.textContent = shot ? shot.kmh.toLocaleString("pl-PL", { minimumFractionDigits: 1, maximumFractionDigits: 1 }) : "–";
  if (shot) {
    const unit = document.createElement("small");
    unit.textContent = " km/h";
    element.append(unit);
  }
}

function goalsInto(element, goals, before) {
  element.textContent = goals ?? "";
  if (before === undefined || goals === undefined || goals <= before) return;
  element.classList.remove("scored");
  void element.offsetWidth; // restarts the animation when two goals come close together
  element.classList.add("scored");
}

function statusText(s) {
  switch (s.phase) {
    case "starting": return "Chwila, uruchamiam…";
    case "playing": return "Gramy!";
    case "failed": return "Mecz przerwany, sprawdź kamerę";
  }
  if (!s.score) return "Czekamy na pierwszy mecz";
  const { left, right } = s.score;
  return (left === right ? "Remis" : left > right ? "Wygrywa żółty!" : "Wygrywa czerwony!") + " Kto następny?";
}

function rankingRow(shot, index) {
  const row = document.createElement("li");
  row.className = shot.side;
  const place = document.createElement("span");
  place.className = "place";
  place.textContent = index + 1 + ".";
  const kmh = document.createElement("span");
  kmhInto(kmh, shot);
  const at = document.createElement("span");
  at.className = "at";
  at.textContent = shot.at.slice(11, 16); // the Host's local time, whatever the TV's clock says
  row.append(place, kmh, at);
  return row;
}

function showButton() {
  clearTimeout(sureTimer);
  sureTimer = null;
  button.classList.remove("sure");
  button.hidden = !state || state.phase === "starting";
  button.textContent = state?.phase === "playing" ? "Zakończ mecz" : "Nowy mecz (spacja)";
}

function show(next) {
  if (state && next.version <= state.version) return; // an older one that came late
  const before = state;
  state = next;
  document.body.dataset.phase = next.phase;
  byId("status").textContent = statusText(next);
  byId("status").title = next.error ?? "";
  goalsInto(byId("left"), next.score?.left, before?.score?.left);
  goalsInto(byId("right"), next.score?.right, before?.score?.right);
  kmhInto(byId("last"), next.lastShot);
  kmhInto(byId("fastest"), next.fastestShot);
  byId("ranking").replaceChildren(...next.evening.fastest.map(rankingRow));
  byId("matches").textContent = "Rozegrane mecze: " + next.evening.matches;
  if (before?.phase !== next.phase) {
    phaseSince = performance.now();
    showButton();
  }
}

const connection = new signalR.HubConnectionBuilder()
  .withUrl("board")
  .withAutomaticReconnect({ nextRetryDelayInMilliseconds: () => RETRY_MS })
  .configureLogging(signalR.LogLevel.Error)
  .build();

function offline() {
  state = null; // a restarted Host counts its versions from the beginning
  document.body.classList.add("offline");
  byId("status").textContent = "Brak połączenia, łączę ponownie…";
  showButton();
}

connection.on("state", next => {
  document.body.classList.remove("offline");
  show(next);
});
connection.onreconnecting(offline);

async function connect() {
  try {
    await connection.start();
  } catch {
    offline();
    setTimeout(connect, RETRY_MS);
  }
}
connection.onclose(() => { offline(); setTimeout(connect, RETRY_MS); });

function press() {
  if (button.hidden || performance.now() - phaseSince < SETTLE_MS) return;
  if (state.phase !== "playing") {
    connection.invoke("Start").catch(() => {});
  } else if (sureTimer === null) {
    button.textContent = "Na pewno zakończyć? Naciśnij jeszcze raz";
    button.classList.add("sure");
    sureTimer = setTimeout(showButton, SURE_MS);
  } else {
    showButton();
    connection.invoke("End").catch(() => {});
  }
}

button.addEventListener("click", () => { button.blur(); press(); });
document.addEventListener("keydown", e => {
  if (e.key !== " " && e.key !== "Enter") return;
  e.preventDefault();
  if (!e.repeat) press();
});

connect();
