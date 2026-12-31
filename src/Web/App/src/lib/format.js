// Numbers with units, as they are written in Slovak. The space before a unit never breaks a line.
const number = (value, digits) => value.toLocaleString('sk', { minimumFractionDigits: digits, maximumFractionDigits: digits });

export const formatMeters = meters => `${number(meters, 0)}\u00a0m`;
export const formatKm = meters => number(meters / 1000, 1);
