// Puts the state of a review together from its entries. The server adds the role to every entry,
// so a controller can't act as the course setter and the other way round.
import { fingerprint } from './courses.js';

// Who may change a comment from one state to another.
const TRANSITIONS = {
  open: { setter: ['fixed'], controller: ['closed'] },
  fixed: { setter: ['open'], controller: ['open', 'closed'] },
  closed: { setter: [], controller: ['open'] },
};

export const allowedStates = (state, role) => TRANSITIONS[state][role] ?? [];

const isText = value => typeof value === 'string';
const isAnchor = anchor => ['control', 'leg', 'course'].includes(anchor?.kind);

export function buildReview(entries) {
  const versions = [];
  const comments = new Map();
  const approvals = new Map();
  const plan = { format: 'long', courses: new Map() };
  let controllerToken;

  for (const entry of entries) {
    const { type, role, at, author } = entry;
    if (type === 'version' && role === 'setter') {
      versions.push({ number: versions.length + 1, blob: entry.blob, note: entry.note, at, author });
    } else if (type === 'format' && role === 'setter' && isText(entry.format)) {
      plan.format = entry.format;
    } else if (type === 'plan' && role === 'setter') {
      // Every entry has only the value that was changed, so that quick changes don't overwrite each other.
      const row = { ...plan.courses.get(entry.course) };
      if (entry.target !== undefined) row.target = entry.target;
      if (entry.pace !== undefined) row.pace = entry.pace;
      plan.courses.set(entry.course, row);
    } else if (type === 'link' && role === 'setter') {
      controllerToken = entry.token;
    } else if (type === 'comment' && isText(entry.id) && isText(entry.text) && isAnchor(entry.anchor) && !comments.has(entry.id)) {
      comments.set(entry.id, {
        id: entry.id, number: comments.size + 1, anchor: entry.anchor, version: entry.version,
        state: 'open', history: [{ kind: 'text', text: entry.text, role, at, author }],
      });
    } else if (type === 'reply' && isText(entry.text)) {
      comments.get(entry.comment)?.history.push({ kind: 'text', text: entry.text, role, at, author });
    } else if (type === 'state') {
      const comment = comments.get(entry.comment);
      if (comment && allowedStates(comment.state, role).includes(entry.state)) {
        comment.state = entry.state;
        comment.history.push({ kind: 'state', state: entry.state, role, at, author });
      }
    } else if (type === 'approval' && role === 'controller') {
      if (entry.fingerprint) approvals.set(entry.course, { fingerprint: entry.fingerprint, at, author });
      else approvals.delete(entry.course);
    }
  }
  return { versions, comments: [...comments.values()], approvals, plan, controllerToken };
}

// 'approved', 'outdated' when the course has changed since it was approved, or 'none'.
export function approvalState(approvals, course) {
  const approval = approvals.get(course.id);
  if (!approval) return 'none';
  return approval.fingerprint === fingerprint(course) ? 'approved' : 'outdated';
}

// Whose turn it is.
export const waitsFor = comment => ({ open: 'setter', fixed: 'controller', closed: null })[comment.state];
