// What this browser remembers: the name of the person, and links of the reviews that they created.
const read = (name, fallback) => {
  try {
    return JSON.parse(localStorage.getItem(name)) ?? fallback;
  } catch {
    return fallback;
  }
};
const write = (name, value) => {
  try {
    localStorage.setItem(name, JSON.stringify(value));
  } catch {
    // Without storage, the person only has to type the name again.
  }
};

export const getAuthor = () => read('author', '');
export const setAuthor = name => write('author', name);
export const getMyReviews = () => read('reviews', []);
export const addMyReview = review => write('reviews', [review, ...getMyReviews()]);
export const removeMyReview = id => write('reviews', getMyReviews().filter(review => review.id !== id));
