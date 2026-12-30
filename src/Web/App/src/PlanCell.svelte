<script>
  // One cell of the plan that can be changed. What the person has typed stays there until it is saved,
  // so that a value from the server never replaces it.
  let { label, stored, format, parse, save, mode } = $props();

  let draft = $state(null);
  let problem = $state('');
  let edits = 0;
  let saving = 0;
  let queue = Promise.resolve();

  function type(event) {
    edits++;
    draft = event.currentTarget.value;
    problem = '';
  }

  async function commit() {
    if (draft === null) return;
    const value = parse(draft);
    if (value === undefined) {
      problem = 'Tejto hodnote nerozumiem, nie je uložená.';
      return;
    }
    problem = '';
    if (saving === 0 && value === (stored ?? null)) {
      draft = null;
      return;
    }
    const edit = edits;
    saving++;
    // Saves go one after another, so that the last one wins.
    const saved = await (queue = queue.then(() => save(value)));
    saving--;
    if (edit !== edits) return;
    if (saved) draft = null;
    else problem = 'Hodnota nie je uložená. Klikni do nej a skús to znova.';
  }

  // Enter goes down the column, as in a spreadsheet. Escape returns the saved value.
  function press(event) {
    if (event.key === 'Escape') {
      edits++;
      draft = null;
      problem = '';
    }
    if (event.key !== 'Enter') return;
    const cell = event.currentTarget.closest('td');
    const next = cell.parentElement.nextElementSibling?.children[cell.cellIndex].querySelector('input');
    if (!next) {
      event.currentTarget.blur();
      return;
    }
    next.focus();
    next.select();
  }
</script>

<input type="text" inputmode={mode} aria-label={label} aria-invalid={!!problem} title={problem}
  value={draft ?? (stored ? format(stored) : '')} oninput={type} onblur={commit} onkeydown={press}>
