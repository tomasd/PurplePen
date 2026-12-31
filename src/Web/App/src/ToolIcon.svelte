<script>
  // The icon of a tool, like the one in Purple Pen.
  let { tool } = $props();
</script>

<svg class="tool-icon" viewBox="0 0 16 16" data-filled={!!tool.filled} aria-hidden="true"><path d={tool.icon} /></svg>
