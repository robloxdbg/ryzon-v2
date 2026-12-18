// Links back to the main site. On create.<domain> that is https://<domain>; locally it is the same origin.
const host = location.host.startsWith('create.') ? location.host.slice('create.'.length) : location.host;
export const mainUrl = (path = '/') => `${location.protocol}//${host}${path}`;
