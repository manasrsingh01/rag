// Small helpers for things the server cannot do: file drops, the Return key, scrolling, and the clipboard.
window.localrag = (() => {
  let allowed = /^$/, extensions = [], app, depth = 0, queue = [], running = false;
  const overlay = on => document.getElementById("drop-overlay")?.classList.toggle("on", on);
  const hasFiles = e => [...(e.dataTransfer?.types ?? [])].includes("Files");

  async function walk(entry, path, out) {
    if (entry.name.startsWith(".")) return;
    if (entry.isFile) { out.push([path + entry.name, await new Promise((ok, no) => entry.file(ok, no))]); return; }
    const reader = entry.createReader();
    for (;;) { // a folder is returned in parts
      const part = await new Promise((ok, no) => reader.readEntries(ok, no));
      if (!part.length) return;
      for (const child of part) await walk(child, path + entry.name + "/", out);
    }
  }

  const listeners = {
    dragenter: e => { if (hasFiles(e)) { e.preventDefault(); depth++; overlay(true); } },
    dragleave: e => { if (hasFiles(e) && --depth <= 0) { depth = 0; overlay(false); } },
    dragover: e => { if (hasFiles(e)) e.preventDefault(); },
    drop: async e => {
      if (!hasFiles(e)) return;
      e.preventDefault(); depth = 0; overlay(false);
      const entries = [...e.dataTransfer.items].map(i => i.webkitGetAsEntry?.()).filter(Boolean), files = [];
      for (const entry of entries) await walk(entry, "", files);
      add(files);
    },
    keydown: e => {
      if ((e.metaKey || e.ctrlKey) && e.key === "k") { e.preventDefault(); document.querySelector(".sidebar .new")?.click(); }
      if (e.key === "/" && !/^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement?.tagName)) { const box = document.querySelector(".composer textarea"); if (box) { e.preventDefault(); box.focus(); } }
      if (e.key === "Escape") document.querySelector(".source-panel .close")?.click();
    },
  };

  async function add(files) {
    const target = await app.invokeMethodAsync("UploadTarget");
    if (!target || !files.length) return;
    queue.push(...files.map(([name, file]) => ({ target, name, file })));
    if (running) return;
    running = true;
    let done = 0, added = 0, unchanged = 0; const problems = [];
    while (done < queue.length) {
      const { target, name, file } = queue[done];
      await app.invokeMethodAsync("UploadProgress", done, queue.length);
      if (!allowed.test(name)) problems.push(`${name}: this file type is not supported yet.`);
      else try {
        const r = await fetch(`/api/v1/collections/${target}/documents?name=${encodeURIComponent(name)}`, { method: "POST", body: file, headers: { "Content-Type": "application/octet-stream" } });
        const answer = await r.json().catch(() => ({}));
        if (!r.ok) problems.push(`${name}: ${answer.message ?? "could not be saved"}.`);
        else if (answer.outcome === "unchanged") unchanged++; else added++;
      } catch { problems.push(`${name}: could not be saved.`); }
      done++;
    }
    queue = []; running = false;
    await app.invokeMethodAsync("UploadDone", added, unchanged, problems);
  }

  return {
    start(reference, types) { app = reference; extensions = types; allowed = new RegExp(`(${types.map(t => t.replace(".", "\\.")).join("|")})$`, "i"); for (const [k, f] of Object.entries(listeners)) window.addEventListener(k, f); },
    stop() { for (const [k, f] of Object.entries(listeners)) window.removeEventListener(k, f); },
    pick(folder) {
      const input = Object.assign(document.createElement("input"), { type: "file", multiple: true });
      if (folder) input.webkitdirectory = true; else input.accept = extensions.join(",");
      input.onchange = () => add([...input.files].map(f => [f.webkitRelativePath || f.name, f]).filter(([n]) => !folder || allowed.test(n)));
      input.click();
    },
    composer(box) {
      const size = () => this.size(box);
      box.addEventListener("input", size);
      box.addEventListener("keydown", e => { if (e.key === "Enter" && !e.shiftKey && !e.isComposing) { e.preventDefault(); box.dispatchEvent(new Event("change", { bubbles: true })); box.form.requestSubmit(); } });
      box.focus(); size();
    },
    size(box) { box.style.height = "auto"; box.style.height = Math.min(box.scrollHeight, 200) + "px"; },
    follow(view) { // stays at the end while an answer is written, unless the reader scrolled up
      let end = true;
      view.addEventListener("scroll", () => { end = view.scrollHeight - view.scrollTop - view.clientHeight < 80; });
      new MutationObserver(() => { if (end) view.scrollTop = view.scrollHeight; }).observe(view, { childList: true, subtree: true, characterData: true });
    },
    toEnd(view) { view.scrollTop = view.scrollHeight; },
    copy: text => navigator.clipboard.writeText(text),
    remember(key, value) { if (value) localStorage.setItem("localrag." + key, value); return localStorage.getItem("localrag." + key); },
  };
})();
