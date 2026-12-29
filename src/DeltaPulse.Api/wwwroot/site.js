const POLL_MS = 2000;
const TIMEOUT_MS = 5000;
const MOVE_SHOWN_MS = 6000;
const MAX_MATCHES = 500; // The most the API returns at once.
const OUTCOMES = ["HomeWin", "Draw", "AwayWin"];
const DATE = new Intl.DateTimeFormat("en-GB", { day: "numeric", month: "short" });
const TIME = new Intl.DateTimeFormat("en-GB", { hour: "2-digit", minute: "2-digit" });

const [search, tabs, message, count, board] =
  ["search", "tabs", "message", "count", "board"].map(id => document.getElementById(id));

let shownBookie;
let live = null; // The open tab's latest odds, or null until they arrive.
let failed = false;
let rows = new Map(); // Rows on the open tab, by match. Includes those the search hides.
let leagues = new Map(); // Table sections on the open tab, by league.
let timer;
let request = new AbortController();

async function getJson(path, signal) {
  const response = await fetch(path, { signal });
  if (!response.ok) throw new Error(`${path} returned ${response.status}`);
  return response.json();
}

/** Loads the open tab now, replacing any request still under way, then again every POLL_MS. */
async function refresh() {
  clearTimeout(timer);
  request.abort();
  const current = request = new AbortController();
  const signal = AbortSignal.any([current.signal, AbortSignal.timeout(TIMEOUT_MS)]);

  try {
    const { sources } = await getJson("api/v1/sources", signal);
    const names = sources.map(s => s.name);
    const wanted = new URLSearchParams(location.hash.slice(1)).get("bookie");
    const bookie = names.includes(wanted) ? wanted : names[0];
    if (bookie !== shownBookie) {
      shownBookie = bookie;
      live = null;
      rows = new Map();
      leagues = new Map();
      showRows();
    }
    showTabs(sources);

    live = bookie === undefined ? { events: [], total: 0 } : await getJson(
      `api/v1/events/live?${new URLSearchParams({ source: bookie, limit: MAX_MATCHES })}`, signal);
    updateRows();
    failed = false;
  } catch (error) {
    if (current.signal.aborted) return; // A newer refresh took over.
    console.warn(error);
    failed = true;
  }

  showRows();
  if (!document.hidden) timer = setTimeout(refresh, POLL_MS);
}

function setText(element, text) {
  if (element.textContent !== text) element.textContent = text;
}

function create(tag, className = "", text = "") {
  const element = document.createElement(tag);
  element.className = className;
  element.textContent = text;
  return element;
}

function showTabs(sources) {
  // Tabs are only rebuilt when the bookies change, so keyboard focus isn't lost.
  if (sources.map(s => s.name).join("\n") !== [...tabs.children].map(tab => tab.dataset.bookie).join("\n")) {
    tabs.replaceChildren(...sources.map(({ name }) => {
      const tab = create("a");
      tab.href = `#${new URLSearchParams({ bookie: name })}`;
      tab.dataset.bookie = name;
      tab.append(create("span", "", name), create("span", "badge"));
      return tab;
    }));
  }
  sources.forEach(({ name, events }, i) => {
    const tab = tabs.children[i];
    setText(tab.lastElementChild, String(events));
    if (name === shownBookie) tab.setAttribute("aria-current", "page");
    else tab.removeAttribute("aria-current");
  });
}

function updateRows() {
  const updated = new Map();
  for (const event of live.events) {
    for (const market of event.markets) {
      const key = JSON.stringify([event.eventId, market.name]);
      const row = rows.get(key) ?? createRow(market.name);
      OUTCOMES.forEach((outcome, i) =>
        updateOdds(row.odds[i], market.prices.find(p => p.outcome === outcome)?.decimalOdds));
      updateMatch(row, event);
      updated.set(key, row);
    }
  }
  rows = updated;

  // Forget leagues without matches, so a page left open doesn't collect them.
  const current = new Set([...rows.values()].map(row => row.league));
  for (const name of leagues.keys()) if (!current.has(name)) leagues.delete(name);
}

function createRow(marketName) {
  const match = marketName.replace(/: Match result$/, "");
  const element = create("tr");
  const time = create("td");
  const [when, clock] = [create("span"), create("span")];
  time.append(when, clock);
  const teams = create("th");
  teams.scope = "row";
  const goals = [create("b"), create("b")];
  teams.append(...match.split(" vs ").map((team, i) => {
    const line = create("span", "team");
    line.append(create("span", "", team), goals[i] ?? "");
    return line;
  }));
  const odds = OUTCOMES.map(() => create("span", "odds"));
  element.append(time, teams, ...odds.map(box => {
    const cell = create("td");
    cell.append(box);
    return cell;
  }));
  return { element, odds, when, clock, goals, match: match.toLowerCase() };
}

/** Shows the score and the minute once a match has started, and the local kick-off time before that. */
function updateMatch(row, { league, kickoffUtc, score }) {
  const kickoff = kickoffUtc && new Date(kickoffUtc);
  row.league = league ?? "Other matches";
  row.element.classList.toggle("live", Boolean(score) && score.clock !== "FT");
  setText(row.when, score ? score.clock ?? "Live" : kickoff ? DATE.format(kickoff) : "–");
  setText(row.clock, !score && kickoff ? TIME.format(kickoff) : "");
  setText(row.goals[0], score ? String(score.home) : "");
  setText(row.goals[1], score ? String(score.away) : "");
}

function createLeague(name) {
  const element = create("tbody");
  const row = create("tr", "league");
  const title = create("th");
  title.scope = "rowgroup";
  title.colSpan = 2 + OUTCOMES.length;
  const matches = create("span", "badge");
  title.append(create("span", "", name), " ", matches);
  row.append(title);
  return { element, row, matches };
}

/** Moving a row would cut its flicker short, so nothing is touched unless the list changed. */
function setChildren(parent, children) {
  if (children.length !== parent.children.length || children.some((child, i) => child !== parent.children[i]))
    parent.replaceChildren(...children);
}

/** Flickers green when the odds shown went up and red when they went down, then keeps an arrow for a while. */
function updateOdds(box, odds) {
  const text = odds?.toFixed(2) ?? "–";
  const change = Number(text) - Number(box.textContent || NaN); // NaN when either has no odds.
  if (change) {
    const move = change > 0 ? "up" : "down";
    box.dataset.move = move;
    box.dataset.movedAt = performance.now();
    box.animate([{ backgroundColor: `var(--${move}-flash)` }, {}], 1000);
  } else if (text === "–" || performance.now() - box.dataset.movedAt > MOVE_SHOWN_MS) {
    delete box.dataset.move;
  }
  setText(box, text);
}

/** Shows the rows that fit the search, and says so when there is nothing to show. */
function showRows() {
  const wanted = search.value.trim().toLowerCase();
  const shown = [...rows.values()].filter(row => row.match.includes(wanted));

  // The API lists matches by kick-off, so the league that plays first comes first.
  const sections = new Map([[null, board.tHead]]);
  for (const [name, matches] of Map.groupBy(shown, row => row.league)) {
    const league = leagues.get(name) ?? createLeague(name);
    leagues.set(name, league);
    setText(league.matches, String(matches.length));
    setChildren(league.element, [league.row, ...matches.map(row => row.element)]);
    sections.set(name, league.element);
  }
  setChildren(board, [...sections.values()]);
  board.hidden = shown.length === 0;
  board.classList.toggle("stale", failed);
  setText(count, String(shown.length));

  setText(message, failed ? "Can't get new odds. Retrying."
    : !live ? "Loading"
    : shownBookie === undefined ? "No bookies are turned on."
    : live.total === 0 ? "No live odds right now."
    : shown.length === 0 ? "No teams match your search."
    : live.total > MAX_MATCHES ? `Only the first ${MAX_MATCHES} of ${live.total} matches are listed.`
    : "");
}

search.addEventListener("input", showRows);
addEventListener("hashchange", refresh);
document.addEventListener("visibilitychange", () => {
  if (document.hidden) clearTimeout(timer);
  else refresh();
});
refresh();
