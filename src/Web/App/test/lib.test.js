import { allCategories, courseNames, eventFileName, setChosen, setLetter } from '../src/lib/categories.js';
import { croppedName, dragArea, moveArea, startArea } from '../src/lib/crop.js';
import { describe, expect, test } from 'vitest';
import { anchorLabel, compareCourses, fingerprint, locate, moveControl, sharedWith } from '../src/lib/courses.js';
import { decryptJson, encryptJson, importKey, newKey } from '../src/lib/crypto.js';
import { parseLink } from '../src/lib/api.js';
import { approvalState, buildReview } from '../src/lib/review.js';
import { courseFacts, estimate, missesTarget, neededPace, parsePace, parseTarget, plannedLength } from '../src/lib/plan.js';
import { BEND, findTool, GAP, getHandles, makeChange, makeMove, REMOVE_BEND, TOOLS, toolsFor } from '../src/lib/tools.js';
import { chooseLevel, planBlocks, planLevels, TILE, tileName, tilesInArea } from '../src/lib/tiles.js';

const control = (id, x, y) => ({ id, kind: 'Normal', code: String(30 + id), number: id, x, y, text: '' });
const course = (controls, id = 1) => ({
  id, name: `T${id}`, controls,
  legs: controls.slice(1).map((to, i) => ({ from: controls[i].id, to: to.id, length: 1, lines: [{ flagged: false, points: [controls[i].x, controls[i].y, to.x, to.y] }] })),
});

let seq = 0;
const entry = (role, content) => ({ seq: ++seq, role, at: '2026-01-01T00:00:00Z', author: role, ...content });
const comment = entry('controller', { type: 'comment', id: 'c', anchor: { kind: 'course', course: 1 }, version: 1, text: 'x' });
const state = (role, value) => entry(role, { type: 'state', comment: 'c', state: value });

describe('review', () => {
  test('only the controller closes a comment', () => {
    expect(buildReview([comment, state('setter', 'closed')]).comments[0].state).toBe('open');
    expect(buildReview([comment, state('setter', 'fixed'), state('controller', 'closed')]).comments[0].state).toBe('closed');
  });

  test('a comment can be opened again', () => {
    const { comments: [result] } = buildReview([comment, state('setter', 'fixed'), state('controller', 'open')]);
    expect(result.state).toBe('open');
    expect(result.history).toHaveLength(3);
  });

  test('entries of the wrong role are ignored', () => {
    const { versions, approvals } = buildReview([
      entry('controller', { type: 'version', blob: 'b' }),
      entry('setter', { type: 'approval', course: 1, fingerprint: 'f' }),
    ]);
    expect(versions).toHaveLength(0);
    expect(approvals.size).toBe(0);
  });

  test('entries without the needed content are ignored', () => {
    const { comments } = buildReview([entry('controller', {}), entry('controller', { type: 'comment', id: 'x', text: 'x' }), comment, entry('setter', { type: 'reply', comment: 'c' })]);
    expect(comments).toHaveLength(1);
    expect(comments[0].history).toHaveLength(1);
  });

  test('an approval ends when the course changes', () => {
    const before = course([control(1, 0, 0), control(2, 10, 0)]);
    const { approvals } = buildReview([entry('controller', { type: 'approval', course: 1, fingerprint: fingerprint(before) })]);
    expect(approvalState(approvals, before)).toBe('approved');
    expect(approvalState(approvals, course([control(1, 0, 0), control(2, 10, 1)]))).toBe('outdated');
    expect(approvalState(approvals, course([control(1, 0, 0)], 2))).toBe('none');
    const flagged = structuredClone(before);
    flagged.legs[0].lines[0].flagged = true;
    expect(approvalState(approvals, flagged)).toBe('outdated');
    expect(approvalState(approvals, { ...before, mapHash: 'new' })).toBe('outdated');
  });
});

describe('courses', () => {
  const before = course([control(1, 0, 0), control(2, 10, 0), control(3, 20, 0)]);

  test('the same course has no changes', () => {
    expect(compareCourses(before, structuredClone(before), 10000)).toBeNull();
  });

  test('finds moved, added and removed controls', () => {
    const changes = compareCourses(before, course([control(1, 0, 0), control(2, 13, 4), control(4, 20, 0)]), 10000);
    expect(changes.moved).toHaveLength(1);
    expect(changes.moved[0]).toMatchObject({ meters: 50, control: { id: 2 } });
    expect(changes.added.map(item => item.id)).toEqual([4]);
    expect(changes.removed.map(item => item.id)).toEqual([3]);
    expect(changes.reordered).toBe(false);
  });

  test('a new control with the ID of a deleted one is not the same control', () => {
    const after = course([control(1, 0, 0), control(2, 10, 0), { ...control(3, 90, 0), code: '99' }]);
    const changes = compareCourses(before, after, 10000);
    expect([changes.moved.length, changes.added.length, changes.removed.length]).toEqual([0, 1, 1]);
    const anchor = { kind: 'control', course: 1, control: 3, code: '33', x: 20, y: 0 };
    expect(locate(anchor, after)).toEqual({ missing: true });
    expect(anchorLabel({ ...anchor, label: '3 (33)' }, after)).toBe('Kontrola 3 (33)');
    // A control that was just clicked on has only an ID.
    expect(anchorLabel({ kind: 'control', control: 3 }, after)).toBe('Kontrola 3 (99)');
    // Only the code has changed.
    expect(locate(anchor, course([{ ...control(3, 20, 0), code: '99' }]))).toEqual({ x: 20, y: 0 });
  });

  test('finds a changed order', () => {
    expect(compareCourses(before, course([control(1, 0, 0), control(3, 20, 0), control(2, 10, 0)]), 10000).reordered).toBe(true);
  });

  test('a comment follows its control and says when it is gone', () => {
    const anchor = { kind: 'control', course: 1, control: 3, code: '33', x: 20, y: 0 };
    expect(locate(anchor, before)).toEqual({ x: 20, y: 0 });
    expect(locate(anchor, course([control(1, 0, 0)]))).toEqual({ missing: true });
    expect(locate({ kind: 'leg', from: 1, to: 2 }, before)).toEqual({ x: 5, y: 0 });
  });

  test('finds other courses with the same leg', () => {
    const other = course([control(1, 0, 0), control(2, 10, 0)], 2);
    expect(sharedWith({ kind: 'leg', from: 1, to: 2 }, before, [before, other])).toEqual(['T2']);
    expect(sharedWith({ kind: 'leg', from: 2, to: 1 }, before, [before, other])).toEqual([]);
  });
});

describe('other objects of a course', () => {
  const course = { controls: [], legs: [], mapHash: 'x' };

  test('their change is found, and a course without them is the same as an old version', () => {
    expect(fingerprint({ ...course, objects: ['a'] })).not.toBe(fingerprint(course));
    expect(compareCourses({ ...course, objects: ['a'] }, { ...course, objects: ['a', 'b'] }, 10000)).toMatchObject({ newObjects: true, reordered: false });
    expect(compareCourses(course, { ...course }, 10000)).toBeNull();
  });

  test('an approval from before drawings were added is still valid', () => {
    const plain = { ...course, kind: 'Normal', controls: [{ id: 1, kind: 'Normal', code: '31', x: 1, y: 2, text: '' }], legs: [{ lines: [{ flagged: false, points: [0, 0, 1, 1] }] }] };
    expect(fingerprint(plain)).toBe('["x","Normal",null,[[1,"Normal","31",1,2,"",null,null,null]],[[[false,[0,0,1,1]]]]]');
  });
});

describe('changes of courses', () => {
  const control = TOOLS.find(tool => tool.kind === 'Normal');
  const leg = { from: 1, to: 2, fromCourseControl: 11, toCourseControl: 12, bends: [5, 5] };
  const area = { id: 7, kind: 'OOB', points: [0, 0, 10, 0, 10, 10, 0, 10] };
  const course = {
    id: 3,
    controls: [{ id: 1, x: 0, y: 0 }, { id: 2, x: 10, y: 0 }],
    numbers: [{ control: 2, courseControl: 12, x: 12, y: 2 }],
    legs: [{ from: 1, to: 2, lines: [{ points: [1, 0, 9, 0] }] }],
  };

  test('a new control goes into the selected leg, or after the selected control', () => {
    expect(makeChange(control, [{ x: 4, y: 1 }], { course: 3, leg })).toEqual({ op: 'addControl', kind: 'Normal', course: 3, x: 4, y: 1, after: 11, before: 12 });
    expect(makeChange(control, [{ x: 4, y: 1 }], { course: 3, courseControl: 12 }, { id: 9 })).toEqual({ op: 'addControl', kind: 'Normal', course: 3, control: 9, after: 12 });
  });

  test('a point is added to the closest side of an area', () => {
    expect(makeChange(BEND, [{ x: -1, y: 5 }], { special: area }).points).toEqual([0, 0, 10, 0, 10, 10, 0, 10, -1, 5]);
    expect(makeChange(BEND, [{ x: 11, y: 5 }], { special: area }).points).toEqual([0, 0, 10, 0, 11, 5, 10, 10, 0, 10]);
  });

  test('an area keeps three corners', () => {
    expect(makeChange(REMOVE_BEND, [{ x: 9, y: 9 }], { special: area }).points).toEqual([0, 0, 10, 0, 0, 10]);
    expect(makeChange(REMOVE_BEND, [{ x: 0, y: 0 }], { special: { ...area, points: [0, 0, 10, 0, 10, 10] } })).toBe(null);
  });

  test('keys choose tools, with Ctrl only those of Purple Pen', () => {
    const tools = [...TOOLS, ...toolsFor(null, leg, null)];
    expect(findTool({ key: 'k' }, tools)).toBe(control);
    expect(findTool({ key: 'a', ctrlKey: true }, tools)).toBe(control);
    expect(findTool({ key: 'c', metaKey: true }, tools)).toBe(undefined);
    expect(findTool({ key: 'B', shiftKey: true }, tools)).toBe(REMOVE_BEND);
    expect(findTool({ key: 'g' }, TOOLS)).toBe(undefined);
    expect(toolsFor({ kind: 'Normal' }, null, null)).toContain(GAP);
    const keys = [...tools, GAP].map(tool => tool.key).filter(Boolean);
    expect(new Set(keys).size).toBe(new Set([...tools, GAP].filter(tool => tool.key)).size);
  });

  test('dragging moves a control, a number, a bend and a corner', () => {
    expect(makeMove({ control: 2 }, 1, 2, { course })).toEqual({ op: 'moveControl', control: 2, x: 11, y: 2 });
    expect(makeMove({ number: 0 }, 1, 2, { course })).toEqual({ op: 'moveNumber', control: 2, courseControl: 12, course: 3, x: 13, y: 4 });
    expect(makeMove({ handle: 0 }, 1, 2, { course, leg })).toEqual({ op: 'moveBend', from: 1, to: 2, index: 0, x: 6, y: 7 });
    expect(makeMove({ handle: 1 }, 1, 2, { course, special: area }).points).toEqual([0, 0, 11, 2, 10, 10, 0, 10]);
    expect(getHandles(null, area)).toHaveLength(4);
  });

  test('legs and the number follow a control that is being dragged', () => {
    const moved = moveControl(course, 2, 1, 2);
    expect(moved.controls[1]).toEqual({ id: 2, x: 11, y: 2 });
    expect(moved.numbers[0]).toMatchObject({ x: 13, y: 4 });
    expect(moved.legs[0].lines[0].points).toEqual([1, 0, 10, 2]);
    expect(course.legs[0].lines[0].points).toEqual([1, 0, 9, 0]);
  });
});

describe('plan', () => {
  test('quick changes of one course are put together, and only the course setter makes them', () => {
    const { plan } = buildReview([
      entry('setter', { type: 'plan', course: 1, target: 95 }), entry('setter', { type: 'plan', course: 1, pace: 300 }),
      entry('controller', { type: 'plan', course: 1, target: 10 }), entry('setter', { type: 'plan', course: 1, pace: null }),
    ]);
    expect(plan.courses.get(1)).toEqual({ target: 95, pace: null });
  });

  test('estimates the length and the time from the pace in the terrain', () => {
    const planned = { length: 10000, climb: 400 };
    expect(estimate(planned, 300)).toEqual({ low: 45, high: 55 });
    expect(plannedLength(95, 380)).toBe(15000);
    expect(plannedLength(95, undefined)).toBeNull();
    expect(neededPace(planned, 50)).toBeCloseTo(300);
    expect(estimate(planned, null)).toBeNull();
    expect(missesTarget({ low: 53, high: 65 }, 60)).toBeNull();
    expect(missesTarget({ low: 53, high: 65 }, 70)).toBe('short');
    expect(missesTarget({ low: 53, high: 65 }, 50)).toBe('long');
  });

  test('reads times and paces', () => {
    expect(['95', '1:35', ' ', '1:75', 'x', '0'].map(parseTarget)).toEqual([95, 95, null, undefined, undefined, undefined]);
    expect(['5:15', '5', '', '5.5', '1:00'].map(parsePace)).toEqual([315, 300, null, undefined, undefined]);
  });

  test('describes a course', () => {
    const facts = courseFacts(course([control(1, 0, 0), control(2, 10, 0), control(3, 10, 10), control(4, 20, 10)]));
    expect(facts).toMatchObject({ controls: 4, averageLeg: 1, averageTurn: 90 });
    expect(courseFacts({ controls: [], legs: [] }).longest).toBeNull();
  });
});

describe('categories', () => {
  test('makes one course for each letter', () => {
    const chosen = setLetter(setLetter({ W35: [], M21: [] }, ['M21'], 'E', true), ['M21', 'M18'], 'A', true);
    expect(courseNames(chosen, '')).toEqual(['M18A', 'M21A', 'M21E', 'W35']);
    expect(courseNames(setLetter(chosen, ['M21'], 'E', false), '')).toEqual(['M18A', 'M21A', 'W35']);
  });

  test('starts with all of them', () => {
    const names = courseNames(allCategories(), '');
    expect(names).toHaveLength(32);
    expect([names[0], names.at(-1)]).toEqual(['M10', 'W75']);
  });

  test('keeps letters when a chosen category is chosen again', () => {
    const chosen = setChosen({ M21: ['A'] }, ['M21', 'M35'], true);
    expect(chosen).toEqual({ M21: ['A'], M35: [] });
    expect(setChosen(chosen, ['M21'], false)).toEqual({ M35: [] });
  });

  test('adds written ones without repeating', () => {
    expect(courseNames({ M21: [] }, ' Open, M21\nOpen;; Náborová 2 ')).toEqual(['M21', 'Open', 'Náborová 2']);
  });

  test('names the file', () => {
    expect(eventFileName(' Jarný pohár 1/2: Borinka ')).toBe('Jarný pohár 1 2 Borinka.ppen');
    expect(eventFileName('???')).toBe('preteky.ppen');
  });
});

describe('cropping', () => {
  const bounds = { left: -100, right: 100, bottom: 0, top: 300 };
  const area = { left: 0, right: 50, bottom: 100, top: 200 };

  test('starts inside of the map', () => {
    expect(startArea(bounds)).toEqual({ left: -80, right: 80, bottom: 30, top: 270 });
  });

  test('drags a corner, the whole rectangle or a new one', () => {
    expect(dragArea(area, { x: 51, y: 199 }, 3)({ x: 70, y: 250 }, bounds)).toEqual({ left: 0, right: 70, bottom: 100, top: 250 });
    expect(dragArea(area, { x: 51, y: 199 }, 3)({ x: -40, y: 50 }, bounds)).toEqual({ left: -40, right: 0, bottom: 50, top: 100 });
    expect(dragArea(area, { x: 20, y: 150 }, 3)({ x: 30, y: 400 }, bounds)).toEqual({ left: 10, right: 60, bottom: 200, top: 300 });
    expect(dragArea(area, { x: -50, y: 50 }, 3)({ x: -200, y: 20 }, bounds)).toEqual({ left: -100, right: -50, bottom: 20, top: 50 });
  });

  test('takes the nearer corner of a small rectangle, and its middle moves it', () => {
    const small = { left: 0, right: 12, bottom: 100, top: 112 };
    expect(dragArea(small, { x: 11, y: 101 }, 14)({ x: 60, y: 60 }, bounds)).toEqual({ left: 0, right: 60, bottom: 60, top: 112 });
    expect(dragArea(small, { x: 6, y: 106 }, 14)({ x: 16, y: 106 }, bounds)).toEqual({ left: 10, right: 22, bottom: 100, top: 112 });
  });

  test('a click beside it changes nothing', () => {
    expect(dragArea(area, { x: -50, y: 50 }, 3)({ x: -48, y: 50 }, bounds)).toBe(area);
  });

  test('is never too small or outside', () => {
    expect(dragArea(area, { x: 95, y: 5 }, 3)({ x: 100, y: 5 }, bounds)).toEqual({ left: 85, right: 95, bottom: 5, top: 15 });
    expect(moveArea(area, -80, 0, bounds, true)).toEqual({ left: 0, right: 10, bottom: 100, top: 200 });
    expect(moveArea(area, 0, 150, bounds, true)).toEqual({ left: 0, right: 50, bottom: 190, top: 200 });
  });

  test('names the file', () => {
    expect([croppedName('Borinka 2026.v2.ocd'), croppedName('mapa')]).toEqual(['Borinka 2026.v2-vyrez.ocd', 'mapa-vyrez']);
  });
});

describe('encryption', () => {
  test('data can be read only with the key and in its place', async () => {
    const key = await importKey(newKey());
    const data = await encryptJson(key, 'a/entry', { text: 'ľšč' });
    expect(new TextDecoder().decode(data)).not.toContain('text');
    expect(await decryptJson(key, 'a/entry', data)).toEqual({ text: 'ľšč' });
    await expect(decryptJson(key, 'b/entry', data)).rejects.toThrow();
    await expect(decryptJson(await importKey(newKey()), 'a/entry', data)).rejects.toThrow();
  });

  test('a link must be whole', () => {
    const hash = `#/${'a'.repeat(32)}/${newKey()}/${'b'.repeat(64)}`;
    expect(parseLink(hash)?.token).toBe('b'.repeat(64));
    expect(parseLink(hash.slice(0, -1))).toBeNull();
  });
});

describe('tiles', () => {
  const bounds = { left: -200, right: 75, bottom: 130, top: 560 };
  const levels = planLevels(bounds);

  test('blocks cover every level', () => {
    for (const block of planBlocks(bounds, levels)) {
      expect(block.left).toBeLessThan(bounds.right);
      expect(block.top).toBeGreaterThan(bounds.bottom);
    }
    const { columns, rows, pixelsPerMm } = levels[0];
    expect(columns * TILE / pixelsPerMm).toBeGreaterThanOrEqual(275);
    expect(rows * TILE / pixelsPerMm).toBeGreaterThanOrEqual(430);
  });

  test('finds the tiles of an area', () => {
    const tiles = levels.flatMap(({ columns, rows }, level) =>
      Array.from({ length: columns * rows }, (_, i) => tileName(level, i % columns, Math.floor(i / columns))));
    const map = { bounds, levels, tiles };
    expect(tilesInArea(map, 0, { left: -199, right: -190, top: 559, bottom: 550 }).map(tile => tile.name)).toEqual(['0-0-0']);
    expect(tilesInArea(map, 0, { left: 500, right: 600, top: 559, bottom: 550 })).toEqual([]);
    expect(tilesInArea(map, 0, { left: -1000, right: 1000, top: 1000, bottom: -1000 })).toHaveLength(levels[0].columns * levels[0].rows);
  });

  test('chooses a sharp level', () => {
    expect(levels[chooseLevel(levels, 3)].pixelsPerMm).toBe(4);
    expect(chooseLevel(levels, 100)).toBe(0);
  });
});
