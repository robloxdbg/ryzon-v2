import { api } from './api.js';
import { workspace, setWorkspace } from './workspace.svelte.js';

export const session = $state({ user: null, groups: [], groupIcons: {}, ready: false, headshot: null });

export async function loadSession() {
  const r = await api('/creator-hub/api/session').catch(() => null);
  session.user = r?.user ?? null;
  session.groups = r?.groups ?? [];
  // A remembered group the user can no longer act for falls back to their own workspace.
  if (workspace.groupId && !session.groups.some(g => g.id === workspace.groupId)) setWorkspace(null);
  if (session.groups.length) {
    api(`/_h/thumbnails/v1/groups/icons?groupIds=${session.groups.map(g => g.id).join(',')}&size=150x150&format=Png&isCircular=false`)
      .then(t => { session.groupIcons = Object.fromEntries((t?.data ?? []).filter(x => x.imageUrl).map(x => [x.targetId, x.imageUrl])); }).catch(() => {});
  }
  if (session.user) {
    api(`/_h/thumbnails/v1/users/avatar-headshot?userIds=${session.user.id}&size=150x150&format=Png&isCircular=false`)
      .then(t => { session.headshot = t?.data?.[0]?.imageUrl ?? null; }).catch(() => {});
  }
  session.ready = true;
}
