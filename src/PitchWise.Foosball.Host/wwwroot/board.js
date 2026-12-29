"use strict";

// The TV page. The connection and the button are in connection.js, the replay of a goal in replay.js.
// Nicks are typed by guests: always put them in with textContent, never as HTML.

/** One line of text that keeps its size from the style sheet unless it is too long for its place. */
function fitInto(element, text) {
  if (text !== undefined) element.textContent = text;
  element.style.fontSize = "";
  const [needed, room] = [element.scrollWidth, element.clientWidth];
  if (needed > room) element.style.fontSize = parseFloat(getComputedStyle(element).fontSize) * room / needed + "px";
}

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
  if (!s.score) return s.players.left || s.players.right ? "Zaraz gramy!" : s.evening.matches ? "Kto następny?" : "Czekamy na pierwszy mecz";
  const { left, right } = s.score;
  const winner = left > right ? s.players.left ?? "żółty" : s.players.right ?? "czerwony";
  return (left === right ? "Remis." : `Wygrywa ${winner}!`) + (s.phase === "saving" ? "" : " Kto następny?");
}

function span(className, text) {
  const element = document.createElement("span");
  element.className = className;
  element.textContent = text;
  return element;
}

function shotRow(shot, index) {
  const row = document.createElement("li");
  const kmh = document.createElement("span");
  kmhInto(kmh, shot);
  // Without a nick the time tells whose shot it was; it is the Host's local time, whatever the TV's clock says.
  row.append(span("place", index + 1 + "."), kmh, shot.nick ? span("who", shot.nick) : span("at", shot.at.slice(11, 16)));
  return row;
}

function winnerRow(player, index) {
  const row = document.createElement("li");
  const wins = span("wins", player.wins);
  const of = document.createElement("small");
  of.textContent = " z " + player.matches;
  wins.append(of);
  row.append(span("place", index + 1 + "."), span("who", player.nick), wins);
  return row;
}

function show(next, before) {
  document.body.dataset.phase = next.phase;
  fitInto(byId("status"), statusText(next));
  byId("status").title = next.error ?? "";
  fitInto(byId("leftName"), next.players.left ?? "Żółty");
  fitInto(byId("rightName"), next.players.right ?? "Czerwony");
  goalsInto(byId("left"), next.score?.left, before?.score?.left);
  goalsInto(byId("right"), next.score?.right, before?.score?.right);
  fitInto(byId("replayLeftName"), next.players.left ?? "Żółty");
  fitInto(byId("replayRightName"), next.players.right ?? "Czerwony");
  byId("replayLeft").textContent = next.score?.left ?? "";
  byId("replayRight").textContent = next.score?.right ?? "";
  kmhInto(byId("last"), next.lastShot);
  kmhInto(byId("fastest"), next.fastestShot);
  byId("ranking").replaceChildren(...next.evening.fastest.map(shotRow));
  byId("winners").hidden = next.evening.winners.length === 0;
  byId("wins").replaceChildren(...next.evening.winners.map(winnerRow));
  byId("matches").textContent = "Rozegrane mecze: " + next.evening.matches;
  button.update(next);
  if (next.phase === "saving" && before?.phase === "playing") replay.stop(); // of an earlier goal: now it is who won that counts
  replay.update(next, before);
}

function offline() {
  fitInto(byId("status"), "Brak połączenia, łączę ponownie…");
  button.update(null);
  replay.stop();
}

const replay = new GoalReplayer(byId("replay"), byId("replayVideo"));
const connection = connectBoard(show, offline);
const button = new MatchButton(byId("button"), "Nowy mecz (spacja)", method => connection.invoke(method).catch(() => {}));

addEventListener("resize", () => { for (const id of ["status", "leftName", "rightName", "replayLeftName", "replayRightName"]) fitInto(byId(id)); });

document.addEventListener("keydown", e => {
  if (e.key !== " " && e.key !== "Enter") return;
  e.preventDefault();
  if (e.repeat) return;
  replay.stop(); // it would cover the question whether to end the match
  button.press();
});
