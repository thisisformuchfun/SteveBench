"use strict";

const group = document.querySelector(".filters");
const buttons = Array.from(group.querySelectorAll("button"));
const runs = Array.from(document.querySelectorAll("details.run"));
const count = document.getElementById("filter-count");
group.hidden = false;

function selectKind(kind) {
  buttons.forEach(button => button.setAttribute("aria-pressed", String(button.dataset.filter === kind)));
  runs.forEach(run => { run.hidden = kind !== "all" && run.dataset.kind !== kind; });
  count.textContent = runs.filter(run => !run.hidden).length + " runs shown";
}
group.addEventListener("click", event => {
  const button = event.target.closest("button[data-filter]");
  if (button) selectKind(button.dataset.filter);
});
function openLinkedRun() {
  const run = runs.find(item => "#" + item.id === location.hash);
  if (run) {
    selectKind("all");
    run.open = true;
  }
}
window.addEventListener("hashchange", openLinkedRun);
openLinkedRun();

const records = document.getElementById("records");
const contextWindow = document.getElementById("window");
const total = document.getElementById("token-total");
const fill = document.getElementById("fill");
const status = document.getElementById("meter-status");
const number = new Intl.NumberFormat("en-US");
function measure() {
  const tokens = Number(records.value);
  const capacity = Number(contextWindow.value);
  const left = capacity - tokens;
  total.textContent = number.format(tokens);
  fill.style.width = Math.min(tokens / capacity * 100, 100) + "%";
  fill.classList.toggle("over", left < 0);
  status.textContent = left < 0
    ? "Archive exceeds the window by " + number.format(-left) + " tokens."
    : number.format(left) + " tokens left before harness overhead.";
}
records.addEventListener("change", measure);
contextWindow.addEventListener("change", measure);
