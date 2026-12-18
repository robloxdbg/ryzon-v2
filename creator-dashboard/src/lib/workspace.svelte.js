// The workspace the dashboard acts for: the signed-in user (groupId null) or one of their groups, as the hub's switcher
// picks it. It is kept across visits, honours ?groupId= in the address, and every dashboard API call carries it.
const saved = Number(new URLSearchParams(location.search).get('groupId') || localStorage.getItem('ryzon-create-group') || 0);
export const workspace = $state({ groupId: saved > 0 ? saved : null });

export function setWorkspace(groupId) {
  workspace.groupId = groupId || null;
  if (workspace.groupId) localStorage.setItem('ryzon-create-group', String(workspace.groupId));
  else localStorage.removeItem('ryzon-create-group');
}

export const withWorkspace = path => !workspace.groupId || !path.startsWith('/creator-hub/api/') ? path
  : `${path}${path.includes('?') ? '&' : '?'}groupId=${workspace.groupId}`;
