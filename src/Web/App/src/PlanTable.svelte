<script>
  // All courses in one table, with target times. The course setter changes them, the controller only reads them.
  import PlanCell from './PlanCell.svelte';
  import { controlLabel } from './lib/courses.js';
  import { courseFacts, estimate, formatPace, FORMATS, missesTarget, neededPace, parsePace, parseTarget, plannedLength } from './lib/plan.js';

  let { courses, plan, isSetter, status, save, onshow } = $props();

  const km = (meters, digits = 1) => (meters / 1000).toLocaleString('sk', { minimumFractionDigits: digits, maximumFractionDigits: digits });
  const NOTE = { short: 'kratšia než cieľ', long: 'dlhšia než cieľ' };

  const rows = $derived(courses.map(course => {
    const { target, pace } = plan.courses.get(course.id) ?? {};
    const range = estimate(course, pace);
    return { course, target, pace, planned: plannedLength(target, pace), range, needed: neededPace(course, target), miss: missesTarget(range, target), ...courseFacts(course) };
  }));
  const missing = $derived(rows.filter(row => row.miss).length);

  function legLabel(course, leg) {
    const [from, to] = [leg.from, leg.to].map(id => {
      const control = course.controls.find(item => item.id === id);
      return control.number ?? controlLabel(control);
    });
    return `${from} → ${to}`;
  }

  // The group shows the choice at once, so it has to go back when the choice wasn't saved.
  async function chooseFormat(event) {
    const group = event.currentTarget;
    if (!await save({ type: 'format', format: group.value })) group.value = plan.format;
  }
</script>

{#snippet editable(course, field, label, stored, format, parse, mode)}
  <td class="numeric">
    {#if isSetter}
      <PlanCell label="{label}, {course.name}" {stored} {format} {parse} {mode} save={value => save({ type: 'plan', course: course.id, [field]: value })} />
    {:else}{stored ? format(stored) : '–'}{/if}
  </td>
{/snippet}

<div class="toolbar cluster">
  <wa-radio-group orientation="horizontal" size="s" class="label-hidden" label="Typ preteku" value={plan.format} disabled={!isSetter} onchange={chooseFormat}>
    {#each Object.entries(FORMATS) as [value, name] (value)}<wa-radio appearance="button" {value}>{name}</wa-radio>{/each}
  </wa-radio-group>
  <span class="text-quiet">Čas aj tempo patria víťazovi. Tempo je odhad pre tento terén vrátane bežného stúpania.</span>
  {#if missing}<span class="push-end" data-tone="attention">Mimo cieľa: {missing}</span>{/if}
</div>

<div>
  <table class="plan-table">
    <thead>
      <tr>
        <th>Trať</th>
        <th class="numeric">Cieľ, min</th>
        <th class="numeric">Tempo v teréne, min/km</th>
        <th class="numeric">Plánovaná dĺžka, km</th>
        <th class="numeric">Dĺžka trate, km</th>
        <th class="numeric">Odhad času, min</th>
        <th class="numeric">Prevýšenie, m</th>
        <th class="numeric">Kontroly</th>
        {#if plan.format === 'long'}
          <th class="numeric">Najdlhší úsek, km</th>
        {:else}
          <th class="numeric">Priemerný úsek, m</th>
          <th class="numeric">{plan.format === 'middle' ? 'Priemerná zmena smeru' : 'Kontroly na km'}</th>
        {/if}
        <th>Review</th>
        <th>Poznámka</th>
      </tr>
    </thead>
    <tbody>
      {#each rows as { course, target, pace, planned, range, needed, miss, controls, longest, averageLeg, averageTurn } (course.id)}
        {const review = $derived(status(course))}
        <tr>
          <th><button class="text-button text-strong" onclick={() => onshow(course.id)}>{course.name}</button></th>
          {@render editable(course, 'target', 'Cieľ v minútach', target, String, parseTarget, 'numeric')}
          {@render editable(course, 'pace', 'Tempo v teréne na kilometer', pace, formatPace, parsePace, 'text')}
          <td class="numeric">{planned ? km(planned) : '–'}</td>
          <td class="numeric">{course.length ? km(course.length) : '–'}</td>
          <td class="numeric" data-tone={miss && 'attention'}>
            {#if range}{range.low} až {range.high}
            {:else if needed}<span class="text-quiet">treba {formatPace(needed)}/km</span>
            {:else}–{/if}
          </td>
          <td class="numeric">{course.climb ?? '–'}</td>
          <td class="numeric">{controls}</td>
          {#if plan.format === 'long'}
            <td class="numeric">
              {#if longest}
                <span class="text-quiet">{legLabel(course, longest)}</span>
                <button class="text-button" aria-label="Ukázať najdlhší úsek trate {course.name}" onclick={() => onshow(course.id, { kind: 'leg', from: longest.from, to: longest.to })}>{km(longest.length)}</button>
              {:else}–{/if}
            </td>
          {:else}
            <td class="numeric">{averageLeg ?? '–'}</td>
            <td class="numeric">
              {#if plan.format === 'middle'}{averageTurn === null ? '–' : `${averageTurn}°`}
              {:else}{course.length ? (controls / course.length * 1000).toLocaleString('sk', { maximumFractionDigits: 1 }) : '–'}{/if}
            </td>
          {/if}
          <td data-tone={review.tone}>{review.text}</td>
          <td class="text-quiet">{NOTE[miss]}</td>
        </tr>
      {/each}
    </tbody>
  </table>
</div>
