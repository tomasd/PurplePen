// Changes courses. Purple Pen in the worker has the event; every change is saved into this browser at once.
import { edit, openEditor, saveEditor, writeVersion } from '../core/core.js';
import { putDraft, putVersionFile } from './drafts.js';

// Reasons that Core/EventEditor.cs gives.
const REASONS = {
  repeated: 'Kontrola nemôže nasledovať sama po sebe a\u00a0na scorelaufe môže byť len raz.',
  variations: 'Poradie na trati s\u00a0vetvami sa tu zatiaľ meniť nedá.',
  order: 'Ďalej sa už posunúť nedá.',
  code: 'Kód musí mať 1 až 3 znaky bez medzier.',
  codeInUse: 'Tento kód už má iná kontrola.',
  noCourse: 'Značka musí zostať aspoň na jednej trati. Ak ju nechceš, zmaž ju.',
  courseName: 'Trať musí mať názov.',
  courseNameInUse: 'Trať s\u00a0týmto názvom už existuje.',
};
const explain = error => {
  const reason = /edit:(\w+)/.exec(error.message)?.[1];
  return REASONS[reason] ?? `Nepodarilo sa to. ${error.message}`;
};

export class Editor {
  event = $state.raw(null);
  error = $state('');
  changed = $state(false); // since the last version
  saving = $state(false);
  saveError = $state('');
  allSymbols = [];
  #id;
  #name;
  #base;
  #dirty = false;
  #edits; // resolves when no change is being made
  #saved; // resolves when everything has been saved, or could not be

  // Opens a draft, see drafts.js, for the review with the ID.
  static async open(id, draft) {
    const editor = new Editor();
    editor.#id = id;
    editor.#name = draft.name;
    editor.#base = draft.base;
    editor.changed = draft.changed;
    const { event, allSymbols } = await openEditor(draft.name, draft.data);
    editor.event = event;
    editor.allSymbols = allSymbols;
    return editor;
  }

  get name() { return this.#name; }

  // Makes a change, see Core/EventEditor.cs, or 'undo' or 'redo'. Returns what it has added, or null if it wasn't possible.
  edit(change) {
    const result = this.#edit(change);
    this.#edits = Promise.allSettled([this.#edits, result]);
    return result;
  }

  async #edit(change) {
    this.error = '';
    try {
      this.event = await edit(change);
    } catch (error) {
      this.error = explain(error);
      return null;
    }
    this.changed = true;
    this.#saved = this.#save();
    return this.event.editing.added;
  }

  // Changes that come while the previous ones are being saved are saved together.
  async #save() {
    this.#dirty = true;
    if (this.saving) return this.#saved;
    this.saving = true;
    try {
      while (this.#dirty) {
        this.#dirty = false;
        await putDraft(this.#id, { name: this.#name, data: await saveEditor(), base: this.#base, changed: this.changed });
      }
      this.saveError = '';
    } catch (error) {
      this.saveError = `Zmeny sa do prehliadača neuložili, stiahni si súbor .ppen. ${error.message}`;
    }
    this.saving = false;
  }

  // Resolves to false when the last change isn't in the browser.
  async finishSaving() {
    await this.#edits;
    await this.#saved;
    return !this.saveError;
  }

  getFile() { return saveEditor(); }
  getVersion() { return writeVersion(); }

  // The changes are in a new version, which has this blob.
  async markSent(blob) {
    this.#base = blob;
    this.changed = false;
    await this.#save();
    await putVersionFile(this.#id, { name: this.#name, data: await saveEditor(), base: blob, changed: false }).catch(() => {});
  }
}
