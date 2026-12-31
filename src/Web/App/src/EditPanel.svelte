<script>
  // Properties of what is selected while courses are being changed, or of the course.
  import ControlDescription from './ControlDescription.svelte';
  import Field from './Field.svelte';
  import SymbolPicker from './SymbolPicker.svelte';
  import { controlLabel } from './lib/courses.js';
  import { BEND, CLOSE_GAP, GAP, hasFreePoints, REMOVE_BEND } from './lib/tools.js';

  // "edit" makes a change and returns what it added, or null.
  let { event, course, courses, allSymbols, control, leg, special, shared, tool = $bindable(), edit, onselect } = $props();

  const id = $derived(course.id || null);
  const FLAGGING = { None: 'Bez značenia', All: 'Celý úsek značený', Begin: 'Značený od kontroly', End: 'Značený na konci' };
  const EXCHANGE = { None: 'Bez výmeny mapy', Exchange: 'Výmena mapy', MapFlip: 'Otočenie mapy' };

  const isShown = item => !special.courses || special.courses.includes(item.id);
  async function toggle(item, { currentTarget }) {
    const { checked } = currentTarget;
    if (await edit({ op: 'changeSpecialCourses', special: special.id, course: item.id || null, shown: checked }) === null) currentTarget.checked = !checked;
  }

  // The field is only for asking, so it is empty again afterwards.
  async function renumber({ currentTarget }) {
    if (currentTarget.value) await edit({ op: 'renumber', first: Math.max(1, Math.round(Number(currentTarget.value))) });
    currentTarget.value = '';
  }
</script>

{#snippet tools(list)}
  <div class="tool-group">{#each list as item (item.op)}<button aria-pressed={tool === item} onclick={() => tool = tool === item ? null : item}>{item.name}</button>{/each}</div>
{/snippet}

{#if control}
  <section class="stack">
    {#if control.symbols}
      <ControlDescription {control} symbols={event.symbols} />
      <p>{control.text}</p>
      <Field label="Kód" maxlength="3" value={control.code} save={code => edit({ op: 'changeCode', control: control.id, code })} />
      {#key control.id}<SymbolPicker {control} {allSymbols} {edit} />{/key}
    {:else if control.text}<p>{control.text}</p>{/if}
    {#if control.kind === 'CrossingPoint'}
      <Field label="Otočenie, stupne" type="number" value={control.angle ?? 0} save={angle => edit({ op: 'rotateControl', control: control.id, angle: Number(angle) })} />
    {/if}
    {#if id && control.kind === 'Normal'}
      {#if course.kind === 'Score'}
        <Field label="Body" type="number" min="0" max="999" value={control.points ?? 0} save={points => edit({ op: 'changePoints', courseControl: control.courseControl, points: Math.round(Number(points)) })} />
      {:else}
        <Field label="Mapa" value={control.exchange ?? 'None'} save={exchange => edit({ op: 'changeExchange', courseControl: control.courseControl, exchange })}>
          {#each Object.entries(EXCHANGE) as [value, name] (value)}<option {value}>{name}</option>{/each}
        </Field>
      {/if}
    {/if}
    {#if control.kind === 'Normal' || control.kind === 'Finish'}{@render tools([GAP, CLOSE_GAP])}{/if}
    {#if shared.length}
      <p class="text-quiet text-meta">Rovnako aj: {shared.join(', ')}. Zmena platí pre všetky.</p>
      {#if id}<button class="text-button" onclick={() => edit({ op: 'separateControl', course: id, control: control.id })}>Dať tejto trati vlastnú kópiu</button>{/if}
    {/if}
    {#if id}<button class="text-button" onclick={() => edit({ op: 'removeFromCourse', course: id, courseControl: control.courseControl })}>Vybrať z&nbsp;trate</button>{/if}
    <button class="text-button" onclick={() => edit({ op: 'deleteControl', control: control.id })}>Zmazať zo všetkých tratí</button>
  </section>
{:else if leg}
  <section class="stack">
    <Field label="Značenie" value={leg.flagging} save={flagging => edit({ op: 'changeFlagging', from: leg.from, to: leg.to, flagging })}>
      {#each Object.entries(FLAGGING) as [value, name] (value)}<option {value}>{name}</option>{/each}
      {#if !(leg.flagging in FLAGGING)}<option value={leg.flagging} disabled>Výdaj mapy na úseku</option>{/if}
    </Field>
    {@render tools([BEND, ...(leg.bends.length ? [REMOVE_BEND] : []), GAP, ...(leg.hasGaps ? [CLOSE_GAP] : [])])}
    <p class="text-quiet text-meta">Nová kontrola sa pridá do tohto úseku.</p>
  </section>
{:else if special}
  <section class="stack">
    {#if special.kind === 'Text'}
      <Field label="Text" maxlength="300" value={special.text} save={text => edit({ op: 'changeText', special: special.id, text })} />
    {/if}
    {#if special.kind === 'OptCrossing'}
      <Field label="Otočenie, stupne" type="number" value={special.angle} save={angle => edit({ op: 'rotateSpecial', special: special.id, angle: Number(angle) })} />
    {/if}
    {#if hasFreePoints(special)}{@render tools([BEND, REMOVE_BEND])}{/if}
    <fieldset class="stack">
      <legend>Na tratiach</legend>
      {#each courses as item (item.id)}
        <label class="check"><input type="checkbox" checked={isShown(item)} onchange={event => toggle(item, event)}> {item.id ? item.name : 'Všetky kontroly'}</label>
      {/each}
    </fieldset>
    <button class="text-button" onclick={() => edit({ op: 'deleteSpecial', special: special.id })}>Zmazať značku</button>
  </section>
{:else if id}
  {#key id}
    <section class="stack">
      <Field label="Názov" maxlength="60" value={course.name} save={name => edit({ op: 'renameCourse', course: id, name })} />
      <Field label="Prevýšenie, m" type="number" min="0" max="9999" value={course.climb ?? ''} save={climb => edit({ op: 'changeClimb', course: id, climb: climb === '' ? null : Number(climb) })} />
      <div class="cluster">
        <button class="text-button" onclick={() => edit({ op: 'sortCourse', course: id, offset: -1 })}>Vyššie</button>
        <button class="text-button" onclick={() => edit({ op: 'sortCourse', course: id, offset: 1 })}>Nižšie</button>
        <button class="text-button" onclick={() => edit({ op: 'duplicateCourse', course: id, name: `${course.name} kópia` })}>Kopírovať trať</button>
        <button class="text-button" onclick={() => edit({ op: 'deleteCourse', course: id })}>Zmazať trať</button>
      </div>
    </section>
  {/key}
  <h2>Poradie kontrol</h2>
  <ol class="control-order">
    {#each course.controls as item, index (`${item.courseControl ?? item.id}-${index}`)}
      <li>
        <button class="control-order__name" onclick={() => onselect({ kind: 'control', control: item.id, courseControl: item.courseControl })}>{controlLabel(item)}</button>
        {#if item.kind !== 'Start' && item.kind !== 'Finish' && item.kind !== 'MapIssue' && course.kind !== 'Score'}
          <button aria-label="Posunúť {controlLabel(item)} skôr" onclick={() => edit({ op: 'moveInCourse', course: id, courseControl: item.courseControl, offset: -1 })}>↑</button>
          <button aria-label="Posunúť {controlLabel(item)} neskôr" onclick={() => edit({ op: 'moveInCourse', course: id, courseControl: item.courseControl, offset: 1 })}>↓</button>
        {/if}
      </li>
    {/each}
  </ol>
{:else}
  <section class="stack">
    <Field label="Názov pretekov" maxlength="200" value={event.title} save={title => edit({ op: 'changeTitle', title })} />
    <label class="field"><span>Prečíslovať od kódu</span><input type="number" min="31" max="900" placeholder="31" onchange={renumber}></label>
    <p class="text-quiet">Tu sú všetky kontroly v&nbsp;lese. Vyber trať vľavo, ak chceš meniť ju.</p>
  </section>
{/if}
