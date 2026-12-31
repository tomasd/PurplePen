// Names of courses for a new event. A category is chosen when "chosen" has it, as { M21: ['A', 'E'], W35: [] }.
export const GENDERS = { M: 'Muži', W: 'Ženy' };
export const AGES = [10, 12, 14, 16, 18, 20, 21, 35, 40, 45, 50, 55, 60, 65, 70, 75];
export const LETTERS = ['A', 'B', 'C', 'E'];

export const MAX_NAME = 60; // the same as when a course is renamed

export const categoriesOf = gender => AGES.map(age => `${gender}${age}`);
export const allCategories = () => Object.fromEntries(Object.keys(GENDERS).flatMap(categoriesOf).map(name => [name, []]));

// Adds or removes categories. The ones that are added again have no letters.
export function setChosen(chosen, names, on) {
  const result = { ...chosen };
  for (const name of names) {
    if (!on) delete result[name];
    else result[name] ??= [];
  }
  return result;
}

// Adds or removes a letter. A category that wasn't chosen becomes chosen.
export const setLetter = (chosen, names, letter, on) => ({
  ...chosen,
  ...Object.fromEntries(names.map(name => [name, LETTERS.filter(item => item === letter ? on : chosen[name]?.includes(item))])),
});

// A category without letters is one course, otherwise there is one for each letter. The ones that were written, separated by commas
// or lines, are added at the end. Purple Pen doesn't allow two courses with the same name.
export function courseNames(chosen, written) {
  const generated = Object.keys(GENDERS).flatMap(categoriesOf).filter(name => chosen[name])
    .flatMap(name => chosen[name].length ? chosen[name].map(letter => name + letter) : [name]);
  return [...new Set([...generated, ...written.split(/[,;\n]/).map(name => name.trim()).filter(name => name)])];
}

// The name of the .ppen file. These characters aren't possible in Windows.
export const eventFileName = title => `${title.replace(/[\\/:*?"<>|\u0000-\u001f]/g, ' ').replace(/\s+/g, ' ').trim().replace(/\.+$/, '') || 'preteky'}.ppen`;
