"use strict";

// The players' page: who plays on which side. It has no keyboard shortcuts, so typing a nick never starts a match.
// Nicks are typed by guests: always put them in with textContent, never as HTML.

const COLORS = { left: "żółty", right: "czerwony" };
const otherSide = side => side === "left" ? "right" : "left";

const input = byId("nick");
let state = null;
let active = null;          // the side being chosen; null when the list is closed
let shownNicks = "";        // what the list was made of

function freeSide(players) {
  return !players.left ? "left" : !players.right ? "right" : null;
}

function statusText(s) {
  switch (s.phase) {
    case "starting": return "Chwila, uruchamiam…";
    case "playing": return `Gramy! ${s.score.left}:${s.score.right}`;
    case "failed": return "Mecz przerwany, sprawdź kamerę";
  }
  return s.score ? `Koniec meczu, ${s.score.left}:${s.score.right}` : "Kto gra?";
}

function showNicks() {
  const typed = input.value.trim().toLocaleLowerCase("pl");
  const nicks = state.nicks.filter(nick => nick.toLocaleLowerCase("pl").includes(typed));
  // Only when it changed: a goal must not swap the button under someone's finger.
  const key = JSON.stringify([nicks, state.players]);
  if (key === shownNicks) return;
  shownNicks = key;
  byId("nicks").replaceChildren(...nicks.map(nick => {
    const button = document.createElement("button");
    button.type = "button";
    button.textContent = nick;
    for (const side of ["left", "right"]) button.classList.toggle(side, state.players[side] === nick);
    button.addEventListener("click", () => seat(nick));
    return button;
  }));
}

function render() {
  byId("status").textContent = statusText(state);
  byId("correcting").hidden = state.phase !== "playing";
  for (const side of ["left", "right"]) {
    const button = byId(side);
    button.querySelector(".nick").textContent = state.players[side] ?? "Wybierz";
    button.classList.toggle("empty", !state.players[side]);
    button.classList.toggle("active", side === active);
    button.setAttribute("aria-pressed", side === active);
  }
  const nobody = !state.players.left && !state.players.right;
  byId("swap").disabled = byId("clear").disabled = nobody;
  byId("picker").hidden = !active;
  if (!active) return;
  byId("picker").className = active;
  byId("who").textContent = `Kto gra jako ${COLORS[active]}?`;
  byId("nobody").hidden = !state.players[active];
  showNicks();
}

function open(side) {
  active = side;
  input.value = "";
  byId("error").textContent = "";
  render();
}

/** @returns What the Host answered, or undefined when the connection broke. */
async function invoke(method, ...args) {
  try {
    return await connection.invoke(method, ...args);
  } catch {
    byId("error").textContent = "Nie udało się, spróbuj jeszcze raz";
  }
}

async function seat(nick) {
  const side = active;
  const accepted = await invoke("Seat", side, nick);
  if (accepted === false) byId("error").textContent = "Nick może mieć do 16 znaków: litery, cyfry, spacje oraz - _ .";
  // Someone may have opened the other side in the meantime.
  if (accepted !== true || active !== side) return;
  if (nick === null) return open(side);
  const other = state?.players[otherSide(side)];
  // Whoever was picked from the other side has just left it, even if that state is still on its way.
  const free = !other || other.toLocaleLowerCase("pl") === nick.trim().toLocaleLowerCase("pl");
  open(free ? otherSide(side) : null);
}

function show(next, before) {
  state = next;
  byId("controls").disabled = false;
  if (!before && !active) active = freeSide(next.players);
  match.update(next);
  render();
}

function offline() {
  byId("controls").disabled = true; // what is typed stays
  byId("status").textContent = "Brak połączenia, łączę ponownie…";
  match.update(null);
}

const connection = connectBoard(show, offline);
const match = new MatchButton(byId("match"), "Nowy mecz", method => invoke(method));

for (const side of ["left", "right"]) byId(side).addEventListener("click", () => open(side === active ? null : side));
byId("swap").addEventListener("click", () => invoke("Swap"));
byId("clear").addEventListener("click", async () => { await invoke("Clear"); open("left"); });
byId("nobody").addEventListener("click", () => seat(null));
input.addEventListener("input", () => { byId("error").textContent = ""; if (state) showNicks(); });
byId("form").addEventListener("submit", e => {
  e.preventDefault();
  if (input.value.trim()) seat(input.value);
});
