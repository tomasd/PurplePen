<script>
  // A labelled field that saves its value when it is left. "save" returns null when the value isn't possible, and the stored one is shown again.
  let { label, value, save, children, ...attributes } = $props();

  async function change({ currentTarget }) {
    if (await save(currentTarget.value.trim()) === null) currentTarget.value = value;
  }
</script>

<label class="field"><span>{label}</span>
  {#if children}<select {value} onchange={change}>{@render children()}</select>
  {:else}<input {value} onchange={change} {...attributes}>{/if}
</label>
