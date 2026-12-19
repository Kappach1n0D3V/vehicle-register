"use strict";

const $ = id => document.getElementById(id);
const form = $("vehicle-form");
const upload = $("document-upload");
const query = $("query");
const searchField = $("search-field");
const suggestionsList = $("suggestions");
const viewer = $("document-viewer");
const viewerImage = $("viewer-image");
const backupDialog = $("backup-dialog");
const backupForm = $("backup-form");
const backupFolder = $("backup-folder");
const backupTarget = $("backup-target");
const storageDialog = $("storage-dialog");
const storageForm = $("storage-form");
const storageFolder = $("storage-folder");
const updateDialog = $("update-dialog");
const numberFormat = new Intl.NumberFormat("en-IN");
const searchable = {
  number: "Vehicle number", ownerName: "Owner name", ownerPhone: "Owner phone",
  buyerName: "Buyer name", buyerPhone: "Buyer phone"
};
const documentLabels = {
  ownerAadhaar: "Owner Aadhaar front", ownerAadhaarBack: "Owner Aadhaar back",
  rc: "RC book front", rcBack: "RC book back",
  buyerAadhaar: "Buyer Aadhaar front", buyerAadhaarBack: "Buyer Aadhaar back", noc: "NOC",
  photoFront: "Front photo", photoRear: "Rear photo", photoLeft: "Left side photo", photoRight: "Right side photo"
};
const ownerAadhaarSlots = ["ownerAadhaar", "ownerAadhaarBack"];
const rcSlots = ["rc", "rcBack"];
const buyerAadhaarSlots = ["buyerAadhaar", "buyerAadhaarBack"];
const buyerPrefix = "extra-buyer-";
const documentInputs = [
  { prefix: "extra-", name: $("additional-name"), button: $("add-document"), list: $("form-additional-docs") },
  { prefix: buyerPrefix, name: $("buyer-additional-name"), button: $("add-buyer-document"), list: $("form-buyer-additional-docs") }
];
const photoSlots = ["photoFront", "photoRear", "photoLeft", "photoRight"];
const imageExtensions = ".jpg,.jpeg,.png,.webp,.gif,.bmp,.tif,.tiff";
const placeholders = {
  all: "Search by vehicle number, name or phone number", number: "Search vehicle numbers",
  ownerName: "Search owner names", ownerPhone: "Search owner phone numbers",
  buyerName: "Search buyer names", buyerPhone: "Search buyer phone numbers"
};
const statusLabel = { all: "All vehicles", stock: "In stock", sold: "Sold" };
const changes = new Map();
const requests = new Map();
const native = window.chrome.webview;
let sequence = 0;
let vehicles = [];
let loaded = false;
let filter = "all";
let view = "inventory";
let current = null;
let inventoryScroll = 0;
let settingsRecord = null;
let cards = true;
try { cards = localStorage.getItem("inventory-layout") !== "table"; } catch {}
let dirty = false;
let formBusy = false;
let uploadSlot;
let additionalDocuments = {};
let choices = [];
let choiceIndex = -1;
let preview = null;
let previewOptions = null;
let previewEpoch = 0;
let toastTimer;
let backupInfo;
let backupFolders = {};
let restoreMode = false;
let backupBusy = false;
let storageBusy = false;
let updateBusy = false;
let startupBusy = false;

native.addEventListener("message", ({ data }) => {
  const request = requests.get(data.sequence);
  if (!request) return;
  requests.delete(data.sequence);
  if (data.error) request.reject(new Error(data.error));
  else request.resolve(data.result);
});

function invoke(action, args = {}) {
  return new Promise((resolve, reject) => {
    const id = ++sequence;
    requests.set(id, { resolve, reject });
    native.postMessage({ action, sequence: id, ...args });
  });
}

function element(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function icon(name) {
  const node = element("span", "icon " + name);
  node.setAttribute("aria-hidden", "true");
  return node;
}

function button(text, className, action) {
  const node = element("button", className, text);
  node.type = "button";
  node.addEventListener("click", action);
  return node;
}

function toast(message, error = false) {
  clearTimeout(toastTimer);
  const node = $("toast");
  node.textContent = message;
  node.classList.toggle("error", error);
  node.hidden = false;
  toastTimer = setTimeout(() => { node.hidden = true; }, 4200);
}

function showView(next, path = "") {
  if (view === "inventory" && next !== "inventory") inventoryScroll = window.scrollY;
  view = next;
  $("back").hidden = next === "inventory";
  for (const name of ["inventory", "detail", "form", "settings"])
    $(name + "-view").hidden = name !== next;
  $("breadcrumb-path").textContent = path;
  $("breadcrumb-path").hidden = !path;
  for (const name of ["inventory", "settings"]) {
    const tab = $(name + "-tab");
    const active = name === (next === "settings" ? "settings" : "inventory");
    tab.classList.toggle("active", active);
    if (active) tab.setAttribute("aria-current", "page");
    else tab.removeAttribute("aria-current");
  }
  window.scrollTo(0, 0);
}

function focusHeading(node) {
  node.tabIndex = -1;
  node.focus({ preventScroll: true });
}

function abandonForm(prompt) {
  if (view !== "form") return true;
  if (formBusy) return false;
  if (prompt && dirty && !window.confirm("Discard the unsaved changes to this vehicle?")) return false;
  for (const attachment of changes.values())
    if (attachment) void invoke("drop", { token: attachment.token });
  changes.clear();
  form.reset();
  dirty = false;
  return true;
}

function openInventory(reset = false, search = false, focus = true) {
  if (!abandonForm(true)) return;
  current = null;
  showView("inventory");
  if (reset) {
    filter = "all";
    query.value = "";
    searchField.value = "all";
    query.placeholder = placeholders.all;
  }
  hideSuggestions();
  renderInventory();
  if (search) query.focus();
  else if (focus) focusHeading($("inventory-title"));
}

function goBack() {
  if (view === "inventory" || !abandonForm(true)) return;
  const record = view === "settings" ? vehicles.find(item => item.id === settingsRecord)
    : view === "form" ? current : null;
  if (record) return openDetail(record, true);
  openInventory(false, false, false);
  window.scrollTo(0, inventoryScroll);
  $("inventory-tab").focus({ preventScroll: true });
}

function normalize(field, value) {
  const text = value.trim().toLocaleLowerCase();
  if (field === "number") return text.replace(/[\s-]/g, "");
  if (field.endsWith("Phone")) return /[a-z]/i.test(text) ? "" : text.replace(/\D/g, "");
  return text.normalize("NFKC").replace(/\s+/g, " ");
}

function scopedFields() {
  return searchField.value === "all" ? Object.keys(searchable) : [searchField.value];
}

function matchingValue(field, value, term) {
  const needle = normalize(field, term);
  return value && needle.length > 0 && normalize(field, value).includes(needle);
}

function visibleVehicles() {
  const term = query.value.trim();
  const fields = scopedFields();
  return vehicles.filter(vehicle => (filter === "all" || vehicle.status === filter) &&
    (!term || fields.some(field => matchingValue(field, vehicle[field], term))));
}

function statusBadge(status) {
  return element("span", "badge " + status, statusLabel[status]);
}

const covers = new IntersectionObserver(entries => {
  for (const { target, isIntersecting } of entries) {
    if (!isIntersecting || !target.isConnected) continue;
    covers.unobserve(target);
    const { id, slot } = target.dataset;
    void loadThumbnail(target, { id, slot });
  }
}, { rootMargin: "120px" });

async function loadThumbnail(target, options) {
  try {
    const src = await invoke("thumbnail", options);
    if (!src || !target.isConnected) return;
    const image = element("img");
    image.alt = documentLabels[options.slot];
    image.src = src;
    target.replaceChildren(image);
  } catch { /* The original can still be opened in the viewer. */ }
}

function vehicleCover(vehicle, slot) {
  const cover = element("span", "vehicle-cover");
  if (slot) {
    cover.append(icon("camera"));
    cover.dataset.id = vehicle.id;
    cover.dataset.slot = slot;
    covers.observe(cover);
  } else {
    cover.append($("car-outline").content.cloneNode(true), element("small", "", "No photos yet"));
  }
  return cover;
}

function makeCard(vehicle) {
  const card = button("", "vehicle-card", () => openDetail(vehicle));
  card.setAttribute("aria-label", vehicle.number);
  const title = element("span", "card-title");
  title.append(element("strong", "", vehicle.number), statusBadge(vehicle.status));
  const photos = photoSlots.filter(slot => vehicle.documents[slot]);
  const info = element("span", "card-info");
  info.append(icon("person"), element("span", "", vehicle.ownerName), icon("document"),
    String(Object.keys(vehicle.documents).length - photos.length), icon("camera"), String(photos.length));
  card.append(title, element("span", "card-model", vehicle.make + " " + vehicle.model + " · " + vehicle.year),
    vehicleCover(vehicle, photos[0]), info);
  return card;
}

function makeRow(vehicle) {
  const row = element("tr");
  const summary = element("td");
  summary.append(button(vehicle.number, "record-number", event => {
    event.stopPropagation();
    openDetail(vehicle);
  }), element("span", "subline", vehicle.make + " " + vehicle.model + " · " + vehicle.year));
  const owner = element("td", "", vehicle.ownerName);
  owner.append(element("span", "subline", vehicle.ownerPhone));
  const buyer = element("td", "", vehicle.buyerName || "—");
  if (vehicle.buyerPhone) buyer.append(element("span", "subline", vehicle.buyerPhone));
  const status = element("td");
  status.append(statusBadge(vehicle.status));
  const documents = element("td");
  const count = element("span", "docs-count");
  const photos = element("td");
  const photoCount = Object.keys(vehicle.documents).filter(slot => photoSlots.includes(slot)).length;
  count.append(icon("document"), element("span", "", Object.keys(vehicle.documents).length - photoCount));
  documents.append(count);
  photos.append(element("span", "docs-count", photoCount + " / 4"));
  const open = element("td", "table-open");
  open.append(icon("right"));
  row.append(summary, owner, buyer, status, documents, photos, open);
  row.addEventListener("click", () => openDetail(vehicle));
  return row;
}

function renderInventory() {
  if (!loaded) return;
  const sold = vehicles.filter(vehicle => vehicle.status === "sold").length;
  $("count-all").textContent = numberFormat.format(vehicles.length);
  $("count-stock").textContent = numberFormat.format(vehicles.length - sold);
  $("count-sold").textContent = numberFormat.format(sold);
  $("records-title").textContent = statusLabel[filter];
  for (const stat of document.querySelectorAll("[data-filter]")) {
    const selected = stat.dataset.filter === filter;
    stat.classList.toggle("selected", selected);
    stat.setAttribute("aria-pressed", String(selected));
  }
  const shown = visibleVehicles();
  covers.disconnect();
  $("cards-layout").setAttribute("aria-pressed", String(cards));
  $("table-layout").setAttribute("aria-pressed", String(!cards));
  $("vehicle-table").hidden = cards;
  $("vehicle-cards").hidden = !cards || !shown.length;
  $("vehicle-cards").replaceChildren(...(cards ? shown.map(makeCard) : []));
  $("vehicle-rows").replaceChildren(...(cards ? [] : shown.map(makeRow)));
  $("records-count").textContent = shown.length === vehicles.length
    ? numberFormat.format(shown.length) + (shown.length === 1 ? " vehicle" : " vehicles")
    : numberFormat.format(shown.length) + " of " + numberFormat.format(vehicles.length) + " vehicles";
  $("empty-state").hidden = shown.length > 0;
  if (shown.length) return;
  const hasQuery = query.value.trim().length > 0;
  $("empty-icon").className = "empty-icon icon " + (hasQuery ? "search" : "car");
  $("empty-title").textContent = hasQuery ? "No vehicles match your search"
    : filter === "stock" ? "No vehicles in stock" : filter === "sold" ? "No sold vehicles" : "No vehicles yet";
  $("empty-copy").textContent = hasQuery ? "Try a different name, phone number, or registration."
    : vehicles.length ? "Choose another status to see your other vehicles." : "Add a vehicle to start your register.";
  $("empty-action").textContent = hasQuery ? "Clear search" : vehicles.length ? "Show all vehicles" : "Add vehicle";
  $("empty-action").hidden = false;
}

async function loadInventory() {
  try {
    vehicles = await invoke("list");
    loaded = true;
    renderInventory();
  } catch (error) {
    $("empty-title").textContent = "Couldn't load your vehicles";
    $("empty-copy").textContent = error.message;
    $("empty-action").textContent = "Try again";
    $("empty-action").hidden = false;
  }
}

function hideSuggestions() {
  choices = [];
  choiceIndex = -1;
  suggestionsList.hidden = true;
  query.setAttribute("aria-expanded", "false");
  query.removeAttribute("aria-activedescendant");
}

function showSuggestions() {
  hideSuggestions();
  const term = query.value.trim();
  if (!term) return;
  const seen = new Set();
  for (const vehicle of visibleVehicles()) {
    for (const field of scopedFields()) {
      if (choices.length >= 7) break;
      const value = vehicle[field];
      const key = field + ":" + normalize(field, value);
      if (!matchingValue(field, value, term) || seen.has(key)) continue;
      seen.add(key);
      choices.push({ field, value });
    }
    if (choices.length >= 7) break;
  }
  if (!choices.length) return;
  const items = choices.map(({ field, value }, index) => {
    const item = element("li", "", value);
    item.id = "suggestion-" + index;
    item.setAttribute("role", "option");
    item.setAttribute("aria-selected", "false");
    item.append(element("small", "", searchable[field]));
    item.addEventListener("mousedown", event => event.preventDefault());
    item.addEventListener("click", () => chooseSuggestion(index));
    return item;
  });
  suggestionsList.replaceChildren(...items);
  suggestionsList.hidden = false;
  query.setAttribute("aria-expanded", "true");
}

function chooseSuggestion(index) {
  const { field, value } = choices[index];
  query.value = value;
  searchField.value = field;
  query.placeholder = placeholders[field];
  hideSuggestions();
  renderInventory();
}

function updateSearch() {
  renderInventory();
  showSuggestions();
}

function detailPanel(title, glyph, fields) {
  const panel = element("section", "panel detail-panel");
  const heading = element("h2");
  const graphic = icon(glyph);
  graphic.classList.add("form-icon");
  heading.append(graphic, title);
  const list = element("dl", "detail-fields");
  for (const [label, value] of fields) {
    const pair = element("div");
    pair.append(element("dt", "", label), element("dd", "", value || "—"));
    list.append(pair);
  }
  panel.append(heading, list);
  return panel;
}

function openDetail(vehicle, resume = false) {
  hideSuggestions();
  current = vehicle;
  const photos = photoSlots.filter(slot => vehicle.documents[slot]);
  const extras = sortedDocuments(vehicle.additionalDocuments);
  const buyerFiles = extras.filter(([slot]) => slot.startsWith(buyerPrefix));
  const generalFiles = extras.filter(([slot]) => !slot.startsWith(buyerPrefix));
  const attached = slots => slots.filter(slot => vehicle.documents[slot]).map(slot => [slot, documentLabels[slot]]);
  const ownerFiles = attached([...ownerAadhaarSlots, ...rcSlots, "noc"]);
  const buyerIds = attached(buyerAadhaarSlots);
  const buyerCount = buyerIds.length + buyerFiles.length;
  const showBuyer = vehicle.status === "sold" || vehicle.buyerName || vehicle.buyerPhone || buyerCount;
  $("record-number").textContent = vehicle.number;
  $("record-status").replaceChildren(statusBadge(vehicle.status));
  $("record-description").textContent = vehicle.make + " " + vehicle.model + " · " + vehicle.year;
  $("record-doc-count").textContent = Object.keys(vehicle.documents).length - photos.length;
  $("record-photo-count").textContent = photos.length + " / 4";

  const summary = detailPanel("Vehicle details", "car", [
    ["Make", vehicle.make], ["Model", vehicle.model], ["Manufacture year", String(vehicle.year)],
    ["Kilometers traveled", vehicle.kilometers === null ? "" : numberFormat.format(vehicle.kilometers) + " km"]
  ]);
  const cover = button("", "hero-photo", () => {
    if (photos.length) openPreview(photos[0], vehicle.documents[photos[0]], documentLabels[photos[0]]);
    else openForm(vehicle, "photos-tab");
  });
  cover.setAttribute("aria-label", photos.length ? "View " + documentLabels[photos[0]] : "Add photos");
  cover.append(vehicleCover(vehicle, photos[0]), element("span", "cover-action", photos.length ? "View photo" : "Add photos"));
  summary.insertBefore(cover, summary.lastChild);
  $("record-vehicle").replaceChildren(summary);

  const contacts = $("record-contacts");
  contacts.replaceChildren();
  for (const person of ["owner", "buyer"]) {
    const buyer = person === "buyer";
    if (buyer && !showBuyer) continue;
    const title = buyer ? "Buyer" : "Owner";
    const panel = detailPanel(title + " details", buyer ? "people" : "person", [
      [title + " name", vehicle[person + "Name"]], [title + " phone number", vehicle[person + "Phone"]]
    ]);
    const count = buyer ? buyerCount : ownerFiles.length + generalFiles.length;
    const label = buyer ? "Buyer documents" : "Owner & vehicle documents";
    const link = button(count ? label + " (" + count + ")" : "Add " + label.toLowerCase(), "text-button", () => {
      if (count) {
        $("file-filter").value = "";
        filterDocuments();
        selectTab("files-tab");
        $("files-tab").focus({ preventScroll: true });
        $(person + "-group").scrollIntoView({ block: "nearest" });
      } else {
        openForm(vehicle, "documents-tab");
        $(person + "-files").scrollIntoView({ block: "nearest" });
      }
    });
    link.append(icon("right"));
    panel.append(link);
    contacts.append(panel);
  }

  $("file-filter").value = "";
  $("record-files").replaceChildren();
  for (const [id, title, files] of [
    ["owner", "Owner & vehicle documents", [...ownerFiles, ...generalFiles]],
    ["buyer", "Buyer documents", [...buyerIds, ...buyerFiles]]
  ]) {
    if (!files.length) continue;
    const group = element("section", "additional-panel");
    group.id = id + "-group";
    const list = element("div", "file-grid");
    for (const [slot, label] of files)
      list.append(documentRow(slot, vehicle.documents[slot], false, label));
    group.append(element("h2", "", title), list);
    $("record-files").append(group);
  }
  filterDocuments();
  const gallery = $("record-photos");
  gallery.replaceChildren(...photos.map(slot => photoCard(slot, vehicle.documents[slot], false)));
  if (!photos.length) gallery.append(element("p", "", "No vehicle photos yet."));
  const editPhotos = button(photos.length ? "Manage photos" : "Add photos", "button secondary", () => openForm(vehicle, "photos-tab"));
  gallery.append(editPhotos);
  const previous = $("detail-view").querySelector('[role="tab"].selected');
  selectTab(resume && previous ? previous.id : "overview-tab");
  showView("detail", vehicle.number);
  focusHeading($("record-number"));
}

function filterDocuments() {
  const term = $("file-filter").value.trim().toLocaleLowerCase();
  let matches = 0;
  for (const group of $("record-files").children) {
    let visible = 0;
    for (const row of group.querySelectorAll(".document-row")) {
      row.hidden = !row.querySelector(".document-label").textContent.toLocaleLowerCase().includes(term);
      if (!row.hidden) visible++;
    }
    group.hidden = !visible;
    matches += visible;
  }
  $("no-files").hidden = matches > 0;
  $("no-files").textContent = term ? "No matching documents." : "No documents yet. Choose Edit vehicle to add files.";
}

function chooseDocument(slot) {
  if (formBusy) return;
  uploadSlot = slot;
  upload.accept = slot.startsWith("extra-") ? "" : photoSlots.includes(slot) ? imageExtensions : ".pdf," + imageExtensions;
  upload.click();
}

function documentRow(slot, name, editable, displayLabel = documentLabels[slot]) {
  const label = documentLabels[slot] || displayLabel;
  const row = element("div", "document-row");
  const summary = element("div", "document-label");
  const fileName = element("small", "", name || "No file attached");
  if (name) fileName.title = name;
  if (editable && slot.startsWith("extra-")) {
    const input = element("input");
    input.value = label;
    input.required = true;
    input.maxLength = 120;
    input.pattern = ".*\\S.*";
    input.setAttribute("aria-label", "Document name for " + name);
    input.addEventListener("input", () => {
      additionalDocuments[slot] = input.value;
      const [view, replace, remove] = row.querySelectorAll("button");
      view.setAttribute("aria-label", "View " + input.value);
      replace.setAttribute("aria-label", "Replace " + input.value);
      remove.title = "Remove " + input.value;
      remove.setAttribute("aria-label", remove.title);
    });
    summary.classList.add("field");
    summary.append(input);
  } else {
    summary.append(element("strong", "", displayLabel));
  }
  summary.append(fileName);
  row.append(icon("document"), summary);
  if (name) {
    const viewButton = button("View", "button secondary", () => openPreview(slot, name, editable && additionalDocuments[slot] || label));
    viewButton.setAttribute("aria-label", "View " + label);
    row.append(viewButton);
  }
  if (editable) {
    const choose = button(name ? "Replace" : "Upload", "button secondary", () => chooseDocument(slot));
    choose.dataset.slot = slot;
    choose.setAttribute("aria-label", (name ? "Replace " : "Upload ") + label);
    row.append(choose);
    if (name) {
      const remove = button("", "icon-button", () => changeAttachment(slot, null));
      remove.append(icon("close"));
      remove.title = "Remove " + label;
      remove.setAttribute("aria-label", remove.title);
      row.append(remove);
    }
  }
  return row;
}

function documentPair(title, slots, getName, editable) {
  const group = element("section", "document-group");
  group.setAttribute("aria-label", title);
  const faces = element("div", "document-face-grid");
  for (const [index, slot] of slots.entries())
    faces.append(documentRow(slot, getName(slot), editable, index === 0 ? "Front" : "Back"));
  group.append(element("h3", "document-group-title", title), faces);
  return group;
}

function ownerDocumentGroups(getName, editable) {
  return [
    documentPair("Owner Aadhaar", ownerAadhaarSlots, getName, editable),
    documentPair("RC book", rcSlots, getName, editable),
    documentRow("noc", getName("noc"), editable, "NOC · Optional")
  ];
}

function photoCard(slot, name, editable) {
  const card = element("article", "photo-card");
  const thumbnail = element("div", "photo-thumb");
  thumbnail.append(icon("camera"));
  card.append(thumbnail, documentRow(slot, name, editable));
  if (name) {
    const attachment = editable ? changes.get(slot) : null;
    const options = attachment ? { token: attachment.token, slot } : { id: current.id, slot };
    void loadThumbnail(thumbnail, options);
  }
  return card;
}

function draftDocumentName(slot) {
  return changes.has(slot) ? changes.get(slot)?.name : current?.documents[slot];
}

function sortedDocuments(documents) {
  return Object.entries(documents).sort(([, a], [, b]) => a.localeCompare(b, undefined, { numeric: true }));
}

function documentGroup(slot) {
  return documentInputs[slot.startsWith(buyerPrefix) ? 1 : 0];
}

function renderAdditionalDocuments() {
  for (const { list } of documentInputs) list.replaceChildren();
  for (const [slot, label] of Object.entries(additionalDocuments))
    documentGroup(slot).list.append(documentRow(slot, draftDocumentName(slot), true, label));
}

function renderFormDocs(focusSlot) {
  $("form-owner-docs").replaceChildren(...ownerDocumentGroups(draftDocumentName, true));
  $("form-buyer-docs").replaceChildren(documentPair("Buyer Aadhaar", buyerAadhaarSlots, draftDocumentName, true));
  $("form-vehicle-photos").replaceChildren(...photoSlots.map(slot => photoCard(slot, draftDocumentName(slot), true)));
  if (focusSlot) form.querySelector('[data-slot="' + focusSlot + '"]').focus();
}

function selectTab(id) {
  for (const tab of $(id).parentElement.children) {
    const active = tab.id === id;
    tab.classList.toggle("selected", active);
    tab.setAttribute("aria-selected", String(active));
    tab.tabIndex = active ? 0 : -1;
    $(tab.getAttribute("aria-controls")).hidden = !active;
  }
}

function updateFileCounts() {
  const slots = new Set([...Object.keys(current?.documents ?? {}), ...changes.keys()]);
  let photos = 0, docs = 0;
  for (const slot of slots) {
    if (!draftDocumentName(slot)) continue;
    if (photoSlots.includes(slot)) photos++;
    else docs++;
  }
  $("document-count").textContent = docs;
  $("photo-count").textContent = photos + " / 4";
}

function openForm(vehicle = null, tab = "details-tab") {
  if (!abandonForm(true)) return;
  hideSuggestions();
  form.reset();
  dirty = false;
  current = vehicle;
  form.elements.year.max = new Date().getFullYear() + 1;
  const values = ["number", "make", "model", "year", "kilometers", "ownerName", "ownerPhone", "buyerName", "buyerPhone"];
  for (const name of values) form.elements[name].value = vehicle?.[name] ?? "";
  form.elements.status.value = vehicle?.status ?? "stock";
  $("form-title").textContent = vehicle ? "Edit vehicle" : "Add vehicle";
  $("form-error").hidden = true;
  $("save-vehicle").disabled = false;
  showView("form", vehicle ? "Edit " + vehicle.number : "Add vehicle");
  selectTab(tab);
  additionalDocuments = Object.fromEntries(sortedDocuments(vehicle?.additionalDocuments ?? {}));
  renderAdditionalDocuments();
  renderFormDocs();
  updateFileCounts();
  updateBuyerFields();
  focusHeading($("form-title"));
}

function updateBuyerFields() {
  const sold = form.elements.status.value === "sold";
  const name = form.elements.buyerName;
  const phone = form.elements.buyerPhone;
  const buyerDoc = buyerAadhaarSlots.some(slot => draftDocumentName(slot)) ||
    Object.keys(additionalDocuments).some(slot => slot.startsWith(buyerPrefix));
  const showBuyer = sold || name.value || phone.value || buyerDoc || $("buyer-additional-name").value.trim();
  $("form-buyer").hidden = !showBuyer;
  $("buyer-files").hidden = !showBuyer;
  $("buyer-requirement").hidden = !sold;
  const column = $(showBuyer ? "owner-column" : "buyer-column");
  if ($("general-documents").parentNode !== column) column.append($("general-documents"));
  name.required = sold;
  phone.required = sold;
}

function formError(message) {
  $("form-error").textContent = message;
  $("form-error").hidden = false;
}

function changeAttachment(slot, attachment) {
  const previous = changes.get(slot);
  if (previous) void invoke("drop", { token: previous.token });
  if (attachment || current?.documents[slot]) changes.set(slot, attachment);
  else changes.delete(slot);
  updateFileCounts();
  dirty = true;
  $("form-error").hidden = true;
  if (slot.startsWith("extra-")) {
    const { name } = documentGroup(slot);
    if (!attachment) delete additionalDocuments[slot];
    else if (!(slot in additionalDocuments)) {
      additionalDocuments[slot] = name.value.trim();
      name.value = "";
    }
    renderAdditionalDocuments();
    updateBuyerFields();
    if (name.closest("[hidden]")) $("additional-name").focus();
    else name.focus();
    return;
  }
  renderFormDocs(slot);
  updateBuyerFields();
}

async function attachFile(slot, file) {
  if (!file || !slot || formBusy) return;
  if (file.size === 0 || file.size > 20 * 1024 * 1024) {
    toast("Choose a file between 1 byte and 20 MB.", true);
    return;
  }
  formBusy = true;
  const { name } = documentGroup(slot);
  name.readOnly = true;
  try {
    const contents = await new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.addEventListener("load", () => resolve(reader.result.split(",", 2)[1]));
      reader.addEventListener("error", () => reject(new Error("This file couldn't be read.")));
      reader.readAsDataURL(file);
    });
    const attachment = await invoke("attach", { name: file.name, contents, slot });
    changeAttachment(slot, attachment);
  } catch (error) {
    toast(error.message, true);
  } finally {
    name.readOnly = false;
    formBusy = false;
  }
}

async function saveVehicle(event) {
  event.preventDefault();
  if (formBusy) return;
  const unfinished = documentInputs.find(({ name }) => name.value.trim());
  if (unfinished) {
    selectTab("documents-tab");
    unfinished.name.focus();
    formError("Upload a file for the new document or clear its name.");
    return;
  }
  formBusy = true;
  form.inert = true;
  $("save-vehicle").disabled = true;
  $("form-error").hidden = true;
  const data = Object.fromEntries(new FormData(form));
  data.additionalDocuments = Object.fromEntries(Object.entries(additionalDocuments).map(([id, label]) => [id, label.trim()]));
  data.id = current?.id ?? "";
  data.revision = current?.revision ?? 0;
  data.year = data.year ? Number(data.year) : null;
  data.kilometers = data.kilometers ? Number(data.kilometers) : null;
  const attachments = Object.fromEntries([...changes].map(([slot, attachment]) => [slot, attachment?.token ?? null]));
  try {
    const saved = await invoke("save", { vehicle: data, changes: attachments });
    vehicles = [saved, ...vehicles.filter(vehicle => vehicle.id !== saved.id)];
    changes.clear();
    dirty = false;
    form.reset();
    openDetail(saved, Boolean(data.id));
    toast("Vehicle saved");
  } catch (error) {
    formError(error.message);
  } finally {
    formBusy = false;
    form.inert = false;
    $("save-vehicle").disabled = false;
  }
}

function setZoom(zoomed) {
  $("viewer-body").classList.toggle("zoomed", zoomed);
  $("zoom-preview").textContent = zoomed ? "Fit to window" : "Zoom in";
  $("zoom-preview").setAttribute("aria-pressed", String(zoomed));
}

function displayPage(image, page) {
  viewerImage.src = image;
  viewerImage.hidden = false;
  $("viewer-message").hidden = true;
  $("zoom-preview").disabled = false;
  preview.page = page;
  $("page-count").textContent = page + " of " + preview.pages;
  $("previous-page").disabled = page <= 1;
  $("next-page").disabled = page >= preview.pages;
  $("viewer-body").scrollTo(0, 0);
}

function viewerError(message) {
  $("viewer-message").textContent = message;
  $("viewer-message").hidden = false;
  viewerImage.hidden = true;
  $("zoom-preview").disabled = true;
}

function openPreview(slot, name, label) {
  $("viewer-title").textContent = label;
  $("viewer-name").textContent = name;
  $("save-copy").hidden = !slot.startsWith("extra-");
  $("save-copy").textContent = "Save a copy";
  $("zoom-preview").hidden = false;
  $("viewer-text").hidden = true;
  $("page-controls").hidden = true;
  viewerImage.removeAttribute("src");
  setZoom(false);
  viewer.showModal();
  $("close-viewer").focus();
  const attachment = view === "form" ? changes.get(slot) : null;
  previewOptions = attachment ? { token: attachment.token } : { id: current.id, slot };
  void loadPreview();
}

async function loadPreview(password) {
  const epoch = ++previewEpoch;
  $("pdf-unlock").hidden = true;
  viewerError("Opening document…");
  try {
    const result = await invoke("preview", { ...previewOptions, password });
    if (epoch !== previewEpoch) return;
    if (result.file) {
      $("zoom-preview").hidden = true;
      if (result.text) {
        $("viewer-name").textContent = "Text preview · " + $("viewer-name").textContent;
        $("viewer-message").hidden = true;
        $("viewer-text").textContent = result.text;
        $("viewer-text").hidden = false;
        $("viewer-body").scrollTo(0, 0);
      } else {
        viewerError("Save a copy to view this file in a compatible app.");
      }
      return;
    }
    if (result.passwordRequired) {
      viewerError(password ? "Incorrect PDF password. Try again." : "Enter the password to view this PDF.");
      $("pdf-unlock").hidden = false;
      $("pdf-password").focus();
      return;
    }
    preview = result;
    $("page-controls").hidden = result.pages <= 1;
    displayPage(result.image, 1);
    delete preview.image;
  } catch (error) {
    if (epoch === previewEpoch) viewerError(error.message);
  }
}

async function movePage(offset) {
  if (!preview || preview.loading) return;
  const page = preview.page + offset;
  if (page < 1 || page > preview.pages) return;
  const epoch = previewEpoch;
  preview.loading = true;
  $("previous-page").disabled = true;
  $("next-page").disabled = true;
  try {
    const image = await invoke("page", { page, session: preview.session });
    if (epoch === previewEpoch) displayPage(image, page);
  } catch (error) {
    if (epoch !== previewEpoch) return;
    toast(error.message, true);
    $("previous-page").disabled = preview.page <= 1;
    $("next-page").disabled = preview.page >= preview.pages;
  } finally {
    if (epoch === previewEpoch) preview.loading = false;
  }
}

$("back").addEventListener("click", goBack);
$("file-filter").addEventListener("input", filterDocuments);
$("edit-vehicle").addEventListener("click", () => {
  const tab = !$("files-pane").hidden ? "documents-tab" : !$("gallery-pane").hidden ? "photos-tab" : "details-tab";
  openForm(current, tab);
});
for (const layout of ["cards", "table"]) {
  $(layout + "-layout").addEventListener("click", () => {
    cards = layout === "cards";
    try { localStorage.setItem("inventory-layout", layout); } catch {}
    renderInventory();
  });
}
$("breadcrumb-home").addEventListener("click", () => openInventory());
$("inventory-tab").addEventListener("click", () => openInventory());
$("settings-tab").addEventListener("click", () => void openSettings());
$("add-vehicle").addEventListener("click", () => openForm());
for (const stat of document.querySelectorAll("[data-filter]"))
  stat.addEventListener("click", () => {
    filter = stat.dataset.filter;
    hideSuggestions();
    renderInventory();
  });

$("empty-action").addEventListener("click", () => {
  if (!loaded) void loadInventory();
  else if (query.value.trim()) {
    query.value = "";
    updateSearch();
    query.focus();
  } else if (vehicles.length) openInventory(true);
  else openForm();
});
query.addEventListener("input", updateSearch);
query.addEventListener("focus", showSuggestions);
query.addEventListener("blur", hideSuggestions);
searchField.addEventListener("change", () => {
  query.placeholder = placeholders[searchField.value];
  renderInventory();
  query.focus();
  showSuggestions();
});
query.addEventListener("keydown", event => {
  if (event.key === "Escape") {
    hideSuggestions();
    return;
  }
  if (event.key === "Enter" && choiceIndex >= 0) {
    chooseSuggestion(choiceIndex);
    event.preventDefault();
    return;
  }
  if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
  if (!choices.length) showSuggestions();
  if (!choices.length) return;
  event.preventDefault();
  const delta = event.key === "ArrowDown" ? 1 : -1;
  if (choiceIndex < 0) choiceIndex = delta > 0 ? 0 : choices.length - 1;
  else choiceIndex = (choiceIndex + delta + choices.length) % choices.length;
  [...suggestionsList.children].forEach((item, index) => {
    item.setAttribute("aria-selected", String(index === choiceIndex));
  });
  query.setAttribute("aria-activedescendant", "suggestion-" + choiceIndex);
});
window.addEventListener("keydown", event => {
  if (event.altKey && event.key === "ArrowLeft" && !document.querySelector("dialog[open]")) {
    event.preventDefault();
    goBack();
    return;
  }
  if (event.ctrlKey && !event.shiftKey && event.key.toLowerCase() === "f" && !viewer.open && !backupDialog.open && !storageDialog.open && !updateDialog.open) {
    event.preventDefault();
    openInventory(false, true);
  }
});
for (const tab of document.querySelectorAll('[role="tab"]')) {
  tab.addEventListener("click", () => selectTab(tab.id));
  tab.addEventListener("keydown", event => {
    const tabs = [...tab.parentElement.children];
    const index = tabs.indexOf(tab);
    const next = { ArrowLeft: index - 1, ArrowRight: index + 1, Home: 0, End: tabs.length - 1 }[event.key];
    if (next === undefined) return;
    event.preventDefault();
    const target = tabs[(next + tabs.length) % tabs.length];
    selectTab(target.id);
    target.focus();
  });
}
for (const link of form.querySelectorAll("[data-docs]")) {
  link.addEventListener("click", () => {
    selectTab("documents-tab");
    const section = $(link.dataset.docs);
    section.querySelector("button").focus({ preventScroll: true });
    section.scrollIntoView({ block: "nearest" });
  });
}
form.addEventListener("invalid", event => {
  if (event.target !== form.querySelector("input:invalid")) return;
  const pane = event.target.closest('[role="tabpanel"]');
  if (pane) selectTab(pane.getAttribute("aria-labelledby"));
}, true);
form.addEventListener("input", event => {
  dirty = true;
  $("form-error").hidden = true;
  if (event.target.name === "status") updateBuyerFields();
});
form.addEventListener("submit", event => void saveVehicle(event));
form.querySelector('input[name="status"][value="sold"]').addEventListener("click", event => {
  if (!event.detail) return;
  updateBuyerFields();
  form.elements.buyerName.focus({ preventScroll: true });
  const buyer = $("form-buyer");
  const target = buyer.offsetHeight + 185 < window.innerHeight ? buyer : buyer.querySelector(".form-fields");
  target.scrollIntoView({ block: "nearest" });
});
for (const { prefix, name, button } of documentInputs) {
  button.addEventListener("click", () => {
    if (!name.value.trim()) {
      name.focus();
      toast("Enter a document name before uploading.", true);
      return;
    }
    chooseDocument(prefix + crypto.randomUUID().replaceAll("-", ""));
  });
}
upload.addEventListener("change", () => {
  const file = upload.files[0];
  upload.value = "";
  void attachFile(uploadSlot, file);
});
$("cancel-edit").addEventListener("click", () => {
  if (!abandonForm(false)) return;
  if (current) openDetail(current, true);
  else openInventory();
});
function closeViewer() {
  previewEpoch++;
  preview = null;
  previewOptions = null;
  $("viewer-text").textContent = "";
  $("pdf-unlock").reset();
  viewerImage.removeAttribute("src");
  void invoke("closePreview");
  viewer.close();
}
$("close-viewer").addEventListener("click", closeViewer);
$("save-copy").addEventListener("click", async () => {
  const epoch = previewEpoch;
  try {
    if (await invoke("saveCopy", previewOptions) && epoch === previewEpoch)
      $("save-copy").textContent = "Copy saved";
  } catch (error) {
    if (epoch === previewEpoch) viewerError(error.message);
  }
});
viewer.addEventListener("cancel", event => {
  event.preventDefault();
  closeViewer();
});
$("pdf-unlock").addEventListener("submit", event => {
  event.preventDefault();
  const password = $("pdf-password").value;
  $("pdf-unlock").reset();
  void loadPreview(password);
});
viewerImage.addEventListener("error", () => viewerError("This image couldn't be displayed."));
$("previous-page").addEventListener("click", () => void movePage(-1));
$("next-page").addEventListener("click", () => void movePage(1));
$("zoom-preview").addEventListener("click", () => setZoom(!$("viewer-body").classList.contains("zoomed")));

function backupMessage(id, text) {
  $(id).textContent = text;
  $(id).hidden = !text;
}

function renderBackup() {
  const destination = backupInfo?.[backupTarget.value];
  const drive = backupTarget.value === "drive";
  const needsPassword = restoreMode || !destination?.configured;
  $("backup-title").textContent = restoreMode ? "Restore a backup" : "Create a backup";
  $("backup-target-label").firstChild.textContent = restoreMode ? "Restore from " : "Back up to ";
  $("backup-folder-label").textContent = drive ? "Google Drive folder" : "Local backup folder";
  backupFolder.placeholder = drive ? "G:\\My Drive\\Vehicle Register" : "D:\\Vehicle backups";
  $("backup-description").textContent = restoreMode
    ? "Select the folder containing Vehicle Register.vrbackup. Restore adds missing records and updates older versions. Newer local records are kept."
    : drive
      ? "Choose a folder in My Drive using Google Drive for desktop. Each backup updates the same encrypted file, including photos and documents."
      : "Choose a folder on this PC. Each backup updates the same encrypted file with your saved vehicles, photos and documents.";
  $("backup-passwords").hidden = !needsPassword;
  $("backup-password").required = needsPassword;
  $("backup-confirm-field").hidden = restoreMode;
  $("backup-confirm").required = needsPassword && !restoreMode;
  $("backup-password-tip").textContent = restoreMode
    ? "Enter the password you chose when making the backup."
    : "Use at least 12 characters. Keep the password to restore the backup.";
  $("backup-mode").hidden = !backupInfo;
  $("backup-mode").textContent = restoreMode ? "Back up instead" : "Restore a backup";
  $("save-backup").lastElementChild.textContent = restoreMode ? "Restore vehicles" : "Back up now";
  $("save-backup").disabled = !backupInfo || backupBusy;
}

function setBackupBusy(busy) {
  backupBusy = busy;
  for (const id of ["close-backup", "browse-backup", "backup-mode", "backup-target", "backup-folder", "backup-password", "backup-confirm"])
    $(id).disabled = busy;
  renderBackup();
}

function selectBackupDestination() {
  const destination = backupInfo?.[backupTarget.value];
  backupFolder.value = backupFolders[backupTarget.value] ?? destination?.folder ?? "";
  $("backup-password").value = "";
  $("backup-confirm").value = "";
  backupMessage("backup-error", "");
  backupMessage("backup-status", !restoreMode && destination?.lastSaved
    ? "Last backup saved to the folder " + new Date(destination.lastSaved).toLocaleString()
    : "");
  renderBackup();
}

async function openBackup() {
  if (backupDialog.open) return;
  backupForm.reset();
  backupInfo = null;
  backupFolders = {};
  restoreMode = false;
  backupMessage("backup-error", "");
  backupMessage("backup-status", "Checking backup settings…");
  setBackupBusy(true);
  backupDialog.showModal();
  try {
    backupInfo = await invoke("backupInfo");
    backupTarget.value = backupInfo.drive.configured && !backupInfo.local.configured ? "drive" : "local";
    selectBackupDestination();
  } catch (error) {
    backupMessage("backup-status", "");
    backupMessage("backup-error", error.message);
  } finally {
    setBackupBusy(false);
    backupFolder.focus();
  }
}

$("drive-backup").addEventListener("click", () => void openBackup());
$("close-backup").addEventListener("click", () => backupDialog.close());
backupDialog.addEventListener("cancel", event => {
  if (backupBusy) event.preventDefault();
});
backupDialog.addEventListener("close", () => backupForm.reset());
backupFolder.addEventListener("input", () => backupFolders[backupTarget.value] = backupFolder.value);
backupTarget.addEventListener("change", selectBackupDestination);

async function browseFolder(input, setBusy, errorId) {
  setBusy(true);
  try {
    const folder = await invoke("browseBackup", { folder: input.value });
    if (folder) {
      input.value = folder;
      input.dispatchEvent(new Event("input"));
    }
  } catch (error) {
    backupMessage(errorId, error.message);
  } finally {
    setBusy(false);
    input.focus();
  }
}

$("browse-backup").addEventListener("click", () => void browseFolder(backupFolder, setBackupBusy, "backup-error"));
$("backup-mode").addEventListener("click", () => {
  restoreMode = !restoreMode;
  selectBackupDestination();
});
backupForm.addEventListener("submit", async event => {
  event.preventDefault();
  if (!backupInfo || backupBusy) return;
  const kind = backupTarget.value;
  const configured = backupInfo[kind].configured;
  const password = restoreMode || !configured ? $("backup-password").value : undefined;
  if (!restoreMode && !configured && password !== $("backup-confirm").value) {
    backupMessage("backup-error", "The two passwords must match.");
    return;
  }
  backupMessage("backup-error", "");
  backupMessage("backup-status", restoreMode ? "Restoring vehicles and documents…" : "Preparing the encrypted backup…");
  setBackupBusy(true);
  try {
    backupInfo = await invoke(restoreMode ? "restoreBackup" : "writeBackup", { kind, folder: backupFolder.value, password });
    $("backup-password").value = "";
    $("backup-confirm").value = "";
    if (restoreMode) {
      await loadInventory();
      const { added, updated, kept, conflicts } = backupInfo.restored;
      const conflictMessage = conflicts ? " " + conflicts + " conflicting record(s) kept locally." : "";
      backupMessage("backup-status", "Restore complete. " + added + " added, " + updated + " updated, " + kept + " kept." + conflictMessage);
    } else {
      backupFolder.value = backupInfo[kind].folder;
      backupFolders[kind] = backupFolder.value;
      backupMessage("backup-status", kind === "drive"
        ? "Backup saved. Google Drive for desktop uploads it when connected."
        : "Encrypted backup saved to the local folder.");
    }
  } catch (error) {
    backupMessage("backup-status", "");
    backupMessage("backup-error", error.message);
  } finally {
    setBackupBusy(false);
  }
});

function setStorageBusy(busy) {
  storageBusy = busy;
  for (const id of ["close-storage", "browse-storage", "storage-folder", "move-storage"])
    $(id).disabled = busy;
}

$("storage-settings").addEventListener("click", async () => {
  if (storageDialog.open) return;
  storageForm.reset();
  backupMessage("storage-error", "");
  backupMessage("storage-status", "Checking local data location…");
  setStorageBusy(true);
  storageDialog.showModal();
  try {
    const info = await invoke("storageInfo");
    storageFolder.value = info.folder;
    backupMessage("storage-status", "");
  } catch (error) {
    backupMessage("storage-status", "");
    backupMessage("storage-error", error.message);
  } finally {
    setStorageBusy(false);
    storageFolder.focus();
  }
});
$("close-storage").addEventListener("click", () => storageDialog.close());
storageDialog.addEventListener("cancel", event => {
  if (storageBusy) event.preventDefault();
});
$("browse-storage").addEventListener("click", () => void browseFolder(storageFolder, setStorageBusy, "storage-error"));
storageForm.addEventListener("submit", async event => {
  event.preventDefault();
  if (storageBusy) return;
  backupMessage("storage-error", "");
  backupMessage("storage-status", "Moving the encrypted database…");
  setStorageBusy(true);
  try {
    const info = await invoke("moveStorage", { folder: storageFolder.value });
    storageFolder.value = info.folder;
    $("settings-storage-folder").textContent = info.folder;
    backupMessage("storage-status", info.previousCopyRetained
      ? "Data location updated. An encrypted copy remains in the previous folder."
      : "Data location saved.");
  } catch (error) {
    backupMessage("storage-status", "");
    backupMessage("storage-error", error.message);
  } finally {
    setStorageBusy(false);
  }
});

function applyTheme(theme, remember = false) {
  const dark = theme === "dark";
  document.documentElement.dataset.theme = dark ? "dark" : "light";
  $("theme-toggle").setAttribute("aria-checked", String(dark));
  if (remember) {
    try { localStorage.setItem("vehicle-register-theme", theme); } catch {}
  }
  void invoke("theme", { dark }).catch(() => {});
}

function showStartupState(enabled) {
  $("startup-toggle").setAttribute("aria-checked", String(enabled));
  $("startup-status").classList.remove("error");
  $("startup-status").textContent = enabled ? "On" : "Off";
}

async function refreshStartup() {
  if (startupBusy) return;
  startupBusy = true;
  $("startup-toggle").disabled = true;
  $("startup-status").classList.remove("error");
  $("startup-status").textContent = "Checking Windows startup…";
  try {
    showStartupState(await invoke("startupInfo"));
  } catch (error) {
    $("startup-status").classList.add("error");
    $("startup-status").textContent = error.message;
  } finally {
    startupBusy = false;
    $("startup-toggle").disabled = false;
  }
}

async function openSettings() {
  if (view === "settings" || !abandonForm(true)) return;
  settingsRecord = current?.id;
  current = null;
  hideSuggestions();
  showView("settings");
  focusHeading($("settings-title"));
  void refreshStartup();
  try {
    const [storage, version] = await Promise.all([invoke("storageInfo"), invoke("appVersion")]);
    $("settings-storage-folder").textContent = storage.folder;
    $("settings-version").textContent = "Installed version " + version;
  } catch (error) {
    toast(error.message, true);
  }
}

$("startup-toggle").addEventListener("click", async () => {
  if (startupBusy) return;
  startupBusy = true;
  $("startup-toggle").disabled = true;
  $("startup-status").textContent = "Saving startup setting…";
  const enabled = $("startup-toggle").getAttribute("aria-checked") !== "true";
  try {
    showStartupState(await invoke("setStartup", { enabled }));
  } catch (error) {
    try {
      showStartupState(await invoke("startupInfo"));
    } catch {}
    toast(error.message, true);
    $("startup-status").classList.add("error");
    $("startup-status").textContent = error.message;
  } finally {
    startupBusy = false;
    $("startup-toggle").disabled = false;
  }
});

function setUpdateBusy(busy) {
  updateBusy = busy;
  for (const id of ["close-update", "check-update", "install-update", "open-releases"])
    $(id).disabled = busy;
}

async function checkUpdate() {
  if (updateBusy) return;
  setUpdateBusy(true);
  $("install-update").hidden = true;
  backupMessage("update-error", "");
  backupMessage("update-status", "Checking GitHub for updates…");
  try {
    const info = await invoke("checkUpdate");
    $("update-version").textContent = "Installed version " + info.currentVersion;
    backupMessage("update-status", info.available
      ? "Version " + info.latestVersion + " is available."
      : "Vehicle Register is up to date. Latest release " + info.latestVersion + ".");
    $("install-update").hidden = !info.available;
  } catch (error) {
    backupMessage("update-status", "");
    backupMessage("update-error", error.message);
  } finally {
    setUpdateBusy(false);
  }
}

$("updates").addEventListener("click", () => {
  if (updateDialog.open) return;
  $("update-version").textContent = "";
  $("install-update").hidden = true;
  updateDialog.showModal();
  void checkUpdate();
});
$("close-update").addEventListener("click", () => updateDialog.close());
updateDialog.addEventListener("cancel", event => {
  if (updateBusy) event.preventDefault();
});
$("check-update").addEventListener("click", () => void checkUpdate());
$("open-releases").addEventListener("click", async () => {
  try { await invoke("openReleases"); }
  catch (error) { backupMessage("update-error", error.message); }
});
$("install-update").addEventListener("click", async () => {
  if (updateBusy) return;
  setUpdateBusy(true);
  backupMessage("update-error", "");
  backupMessage("update-status", "Downloading and verifying the installer. Vehicle Register will reopen after the update.");
  try {
    await invoke("installUpdate");
  } catch (error) {
    backupMessage("update-status", "");
    backupMessage("update-error", error.message);
    setUpdateBusy(false);
  }
});

let initialTheme = window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
try { initialTheme = localStorage.getItem("vehicle-register-theme") || initialTheme; } catch {}
applyTheme(initialTheme);
$("theme-toggle").addEventListener("click", () => {
  applyTheme(document.documentElement.dataset.theme === "dark" ? "light" : "dark", true);
});

void loadInventory();
