#!/usr/bin/env python3
"""Builds Ryzon's copy of Nexus Dynamics (Dev Equip's admin panel, MPL-2.0) that the site puts into every game.

    python3 tools/game-addons/build_nexus.py <nexusdynamics.rbxm>

Writes server/src/Rbx.Api/Site/game-addons/nexus-dynamics.rbxmx: the "Nexus Dynamics" ModuleScript (with its innit
Script) ready to sit in ServerScriptService. Changes from Dev Equip's model:
- Ranks are Ryzon's staff only. RankService reads them from the RyzonStaff ModuleScript under it, which the site fills
  in for each server (GameAddons.cs). The game's owner gets no rank and the panel's own rank data store isn't read, so
  the topbar button and the panel are for staff only. In-game grants last for that server only.
- Its data stores are "Ryzon Nexus // Data v2.0", so a game's own copy of Nexus (and its /setup) stays separate.
- Path requires (require("./Connector")) become instance paths: neither game server resolves string requires.
- No requests to google.com / ip-api.com at startup, no PackageLink, and the developer id lookup can't stop the boot.
- A RyzonBadges Script sets the staff and badge colour attributes the player list reads (RyzonPlayerListAdminBadge,
  RyzonBadgeColor), from the same RyzonStaff module.
"""
import os, re, subprocess, sys, tempfile
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, 'server', 'src', 'Rbx.Api', 'Site', 'game-addons', 'nexus-dynamics.rbxmx')
STORE_OLD, STORE_NEW = 'Nexus Dynamics // Data v2.0', 'Ryzon Nexus // Data v2.0'
STAFF_PLACEHOLDER = '--[[RYZON_STAFF]]'


def props(item):
    return {p.get('name'): p for p in item.find('Properties')}


def name_of(item):
    return props(item)['Name'].text


def child(item, name):
    return next((c for c in item.findall('Item') if name_of(c) == name), None)


def path_require(source):
    """require("./A/B") -> require(script.Parent:FindFirstChild("A"):FindFirstChild("B")); "../" climbs one more Parent; "@self/" starts at script."""
    def repl(m):
        quote, path = m.group(1), m.group(2)
        segments = path.split('/')
        if segments[0] == '@self':
            expr, segments = 'script', segments[1:]
        elif segments[0] == '.':
            expr, segments = 'script.Parent', segments[1:]
        elif segments[0] == '..':
            expr = 'script.Parent'
            while segments and segments[0] == '..':
                expr += '.Parent'
                segments = segments[1:]
        else:
            return m.group(0)
        for s in segments:
            if s:
                # FindFirstChild, not indexing: a child named like a member ("Changed") would give the member.
                expr += ':FindFirstChild(' + quote + s + quote + ')'
        return 'require(' + expr + ')'
    return re.sub(r'require\(\s*(["\'])((?:\.\.?|@self)/[^"\']*)\1\s*\)', repl, source)


def replace(source, old, new, what):
    if old not in source:
        sys.exit(f'build_nexus: {what} not found; the model changed, update this script')
    return source.replace(old, new)


RANK_HEADER = '''-- Ryzon: ranks come from Ryzon's staff list for this server (the RyzonStaff module, filled in by the site), never from
-- the data store, so only staff get the panel. Grants made in game last for this server.
local RyzonStaff = require(script.RyzonStaff)
local RyzonGranted = {}
local function RyzonRanks()
	local ranks = {}
	for _, rank in Template.Ranks do
		if typeof(rank) == "table" and rank[2] ~= "None" then
			local ids = {}
			for userId, rankId in RyzonStaff.ranks do
				if rankId == rank[1] and RyzonGranted[userId] == nil then table.insert(ids, tonumber(userId)) end
			end
			for userId, rankName in RyzonGranted do
				if rankName == rank[2] then table.insert(ids, tonumber(userId)) end
			end
			table.insert(ranks, { rank[1], rank[2], ids })
		elseif typeof(rank) == "table" then
			table.insert(ranks, rank)
		end
	end
	return { Ranks = ranks, Assign = { Assets = {}, Gamepasses = {}, Groups = {} } }
end

'''

RANK_FOOTER = '''
-- Ryzon: grant and revoke for this server only (a staff member's site rank comes back on the next server).
Cache.Constructor.Grant = function(self, userId, rankName)
	RyzonGranted[tonumber(userId)] = rankName
	self.RankList = RyzonRanks()
	self.Granted:Fire(userId, self:GetRankInfo(rankName))
end
Cache.Constructor.Revoke = function(self, userId)
	RyzonGranted[tonumber(userId)] = "None"
	self.RankList = RyzonRanks()
	self.Revoked:Fire(userId)
end
Cache.Constructor.RankList = RyzonRanks()
'''

BADGES = '''-- Ryzon: the player list's admin icon and coloured verified badge (the game server's CoreGui reads these attributes).
local Players = game:GetService("Players")
local staff = require(script.Parent["source-code@2.0.6"].Services.RankService.RyzonStaff)
local function mark(player)
	local id = tostring(player.UserId)
	if staff.admins[id] then player:SetAttribute("RyzonPlayerListAdminBadge", true) end
	if staff.colors[id] then player:SetAttribute("RyzonBadgeColor", staff.colors[id]) end
end
Players.PlayerAdded:Connect(mark)
for _, player in Players:GetPlayers() do mark(player) end
'''


def new_item(cls, name, source):
    item = ET.Element('Item', {'class': cls, 'referent': ''})
    p = ET.SubElement(item, 'Properties')
    ET.SubElement(p, 'string', {'name': 'Name'}).text = name
    if cls == 'Script':
        ET.SubElement(p, 'bool', {'name': 'Disabled'}).text = 'false'
    ET.SubElement(p, 'ProtectedString', {'name': 'Source'}).text = source
    return item


def main(rbxm):
    with tempfile.TemporaryDirectory() as tmp:
        xml_path = os.path.join(tmp, 'nexus.rbxmx')
        subprocess.run(['node', os.path.join(ROOT, 'render', 'src', 'place2xml.js'), rbxm, xml_path], check=True)
        tree = ET.parse(xml_path)
    root = tree.getroot()
    folder = root.find('Item')
    nexus = child(folder, 'Nexus Dynamics') if folder is not None and name_of(folder) != 'Nexus Dynamics' else folder
    if nexus is None:
        sys.exit('build_nexus: no "Nexus Dynamics" ModuleScript in the model')
    source_code = child(nexus, 'source-code@2.0.6')
    services = child(source_code, 'Services')
    rank_service = child(services, 'RankService')
    templates = child(source_code, 'Templates')

    # PackageLink: an update link to Dev Equip's package, not wanted in every game.
    for item in list(source_code.findall('Item')):
        if item.get('class') == 'PackageLink':
            source_code.remove(item)

    for item in nexus.iter('Item'):
        p = props(item)
        if 'Source' not in p:
            continue
        text = p['Source'].text or ''
        text = path_require(text).replace(STORE_OLD, STORE_NEW)
        n = name_of(item)
        if item is rank_service:
            text = replace(text, 'Template = require(Libraries.Templates.RankTemplate)\n',
                           'Template = require(Libraries.Templates.RankTemplate)\n' + RANK_HEADER, 'RankService template require')
            text = replace(text, 'AutoRankOwner = true,', 'AutoRankOwner = false,', 'AutoRankOwner')
            text = replace(text, 'self.RankList = Libraries.DataStore:GetAsync("RankService") or Template',
                           'self.RankList = RyzonRanks()', 'RefreshRanks')
            text = replace(text, 'return Cache.Constructor :: Types.RankService', RANK_FOOTER + 'return Cache.Constructor :: Types.RankService', 'RankService return')
        elif item.get('class') == 'ModuleScript' and n == 'RankTemplate':
            # The owner rank takes user ids like the others (Ryzon administrators).
            text = replace(text, '{5,      "Owner",                       };', '{5,      "Owner",          { "", 0 }    };', 'Owner rank')
        elif n == 'innit':
            text = ('local nexus = script.Parent\n'
                    'nexus.Parent = game:GetService("ServerScriptService")\n'
                    'require(nexus["source-code@2.0.6"])\n')
        elif n == 'source-code@2.0.6':
            text = replace(text, 'game:GetService("Players"):SetAttribute("DeveloperId", require(script.Libraries.Util).GetDeveloperId())',
                           'pcall(function() game:GetService("Players"):SetAttribute("DeveloperId", require(script.Libraries.Util).GetDeveloperId()) end)',
                           'DeveloperId')
            text = replace(text, 'game:GetService("HttpService"):GetAsync("https://www.google.com") ', '', 'google check')
            region = text.index('----- || REGION || -----')
            end = text.index('----- || REPLICATION || -----')
            text = text[:region] + text[end:]
        p['Source'].text = text

    rank_service.append(new_item('ModuleScript', 'RyzonStaff',
                                 'return ' + STAFF_PLACEHOLDER + ' { ranks = {}, admins = {}, colors = {} }\n'))
    nexus.append(new_item('Script', 'RyzonBadges', BADGES))

    # Referents of their own, so they can't collide with the place's.
    refs = {}
    for i, item in enumerate(nexus.iter('Item')):
        old = item.get('referent')
        item.set('referent', f'RYZNX{i}')
        if old:
            refs[old] = f'RYZNX{i}'
    for item in nexus.iter('Item'):
        for p in item.find('Properties'):
            if p.tag == 'Ref' and p.text in refs:
                p.text = refs[p.text]
            elif p.tag == 'Ref' and p.text not in (None, 'null'):
                p.text = 'null'

    out = ET.Element('roblox', {'version': '4'})
    out.append(nexus)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    ET.ElementTree(out).write(OUT, encoding='utf-8', xml_declaration=False)
    print('wrote', OUT, os.path.getsize(OUT), 'bytes,', sum(1 for _ in nexus.iter('Item')), 'instances')


if __name__ == '__main__':
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
