// The experience menu, in the Creator Hub's groups, holding the pages Ryzon's servers and RCC support.
export const experienceNav = [
  { slug: 'overview', label: 'Overview' },
  { group: 'settings', label: 'Publish settings', items: [
    { slug: 'manage-audience', label: 'Manage audience' },
    { slug: 'game-details', label: 'Game details' },
  ] },
  { group: 'configure', label: 'Configurations', items: [
    { slug: 'places', label: 'Places' },
    { slug: 'server-management', label: 'Server management' },
    { slug: 'analytics/data-stores', label: 'Data Stores Manager' },
  ] },
  { group: 'analytics', label: 'Analytics', items: [
    { slug: 'analytics/engagement', label: 'Engagement' },
    { slug: 'analytics/audience', label: 'Players' },
  ] },
  { group: 'monetization', label: 'Monetization', items: [
    { slug: 'monetization/developer-products', label: 'Developer products' },
    { slug: 'monetization/passes', label: 'Passes' },
  ] },
  { slug: 'activity-history', label: 'Activity history' },
  { slug: 'social-links', label: 'Social links' },
  { slug: 'associated-items', label: 'Badges' },
  { group: 'safety', label: 'Safety', items: [
    { slug: 'safety/bans', label: 'Moderation' },
  ] },
];

export const pageLabel = slug => {
  for (const n of experienceNav) {
    if (n.slug === slug) return n.label;
    for (const i of n.items ?? []) if (i.slug === slug) return i.label;
  }
  return null;
};
