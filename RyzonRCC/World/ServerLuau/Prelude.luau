          
                                                                                                    
                                                                                                           
                                                                                                               
                                                                      

local N = __n
local GLOBALS = _G
local rawtypeof = typeof
local type = type                                                                                  
local now = 0
local currentDt = 1 / 30

local function log(level, ...)
	local parts = table.pack(...)
	for i = 1, parts.n do parts[i] = tostring(parts[i]) end
	N.log(level, table.concat(parts, " ", 1, parts.n))
end

local function cap(k)
	return string.upper(string.sub(k, 1, 1)) .. string.sub(k, 2)
end

                                                                                                               
            
                                                                                                               

local V3 = { __type = "Vector3" }
local V2 = { __type = "Vector2" }
local CF = { __type = "CFrame" }
local C3 = { __type = "Color3" }
local BC = { __type = "BrickColor" }
local UD = { __type = "UDim" }
local UD2 = { __type = "UDim2" }
local RAY = { __type = "Ray" }
local EI = { __type = "EnumItem" }
local ET = { __type = "Enum" }
local ENUMS = { __type = "Enums" }

local function v3(x, y, z) return setmetatable({ X = x or 0, Y = y or 0, Z = z or 0 }, V3) end
local function isv3(v) return getmetatable(v) == V3 end

local V3m = {}
function V3m.Lerp(a, b, t) return v3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t) end
function V3m.Dot(a, b) return a.X * b.X + a.Y * b.Y + a.Z * b.Z end
function V3m.Cross(a, b) return v3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X) end
function V3m.FuzzyEq(a, b, eps) eps = eps or 1e-5; return math.abs(a.X - b.X) <= eps and math.abs(a.Y - b.Y) <= eps and math.abs(a.Z - b.Z) <= eps end
function V3m.Min(a, b) return v3(math.min(a.X, b.X), math.min(a.Y, b.Y), math.min(a.Z, b.Z)) end
function V3m.Max(a, b) return v3(math.max(a.X, b.X), math.max(a.Y, b.Y), math.max(a.Z, b.Z)) end
function V3m.Abs(a) return v3(math.abs(a.X), math.abs(a.Y), math.abs(a.Z)) end
function V3m.Floor(a) return v3(math.floor(a.X), math.floor(a.Y), math.floor(a.Z)) end
function V3m.Ceil(a) return v3(math.ceil(a.X), math.ceil(a.Y), math.ceil(a.Z)) end
function V3m.Angle(a, b)
	local d = V3m.Dot(a, b) / (math.max(1e-9, math.sqrt(V3m.Dot(a, a) * V3m.Dot(b, b))))
	return math.acos(math.clamp(d, -1, 1))
end
local function v3mag(a) return math.sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z) end
local function v3unit(a)
	local m = v3mag(a)
	if m == 0 then return v3(0 / 0, 0 / 0, 0 / 0) end
	return v3(a.X / m, a.Y / m, a.Z / m)
end
V3.__index = function(v, k)
	if k == "x" then return rawget(v, "X") elseif k == "y" then return rawget(v, "Y") elseif k == "z" then return rawget(v, "Z") end
	if k == "Magnitude" or k == "magnitude" then return v3mag(v) end
	if k == "Unit" or k == "unit" then return v3unit(v) end
	return V3m[k] or V3m[cap(k)]
end
V3.__add = function(a, b) return v3(a.X + b.X, a.Y + b.Y, a.Z + b.Z) end
V3.__sub = function(a, b) return v3(a.X - b.X, a.Y - b.Y, a.Z - b.Z) end
V3.__mul = function(a, b)
	if type(a) == "number" then return v3(b.X * a, b.Y * a, b.Z * a) end
	if type(b) == "number" then return v3(a.X * b, a.Y * b, a.Z * b) end
	return v3(a.X * b.X, a.Y * b.Y, a.Z * b.Z)
end
V3.__div = function(a, b)
	if type(b) == "number" then return v3(a.X / b, a.Y / b, a.Z / b) end
	if type(a) == "number" then return v3(a / b.X, a / b.Y, a / b.Z) end
	return v3(a.X / b.X, a.Y / b.Y, a.Z / b.Z)
end
V3.__idiv = function(a, b) local r = V3.__div(a, b); return v3(math.floor(r.X), math.floor(r.Y), math.floor(r.Z)) end
V3.__unm = function(a) return v3(-a.X, -a.Y, -a.Z) end
local function same(x, y) return math.abs(x - y) <= 1e-6 * math.max(1, math.abs(x)) end
V3.__eq = function(a, b) return same(a.X, b.X) and same(a.Y, b.Y) and same(a.Z, b.Z) end
V3.__tostring = function(a) return string.format("%g, %g, %g", a.X, a.Y, a.Z) end

local Vector3 = {}
function Vector3.new(x, y, z) return v3(tonumber(x) or 0, tonumber(y) or 0, tonumber(z) or 0) end
Vector3.zero = v3(0, 0, 0)
Vector3.one = v3(1, 1, 1)
Vector3.xAxis = v3(1, 0, 0)
Vector3.yAxis = v3(0, 1, 0)
Vector3.zAxis = v3(0, 0, 1)
local NORMALS = { [0] = v3(1, 0, 0), v3(0, 1, 0), v3(0, 0, 1), v3(-1, 0, 0), v3(0, -1, 0), v3(0, 0, -1) }
function Vector3.FromNormalId(n) if type(n) == "table" then n = n.Value end return NORMALS[n] or v3() end
function Vector3.FromAxis(a) if type(a) == "table" then a = a.Value end return ({ [0] = v3(1, 0, 0), v3(0, 1, 0), v3(0, 0, 1) })[a] or v3() end

local function v2(x, y) return setmetatable({ X = x or 0, Y = y or 0 }, V2) end
V2.__index = function(v, k)
	if k == "x" then return rawget(v, "X") elseif k == "y" then return rawget(v, "Y") end
	if k == "Magnitude" or k == "magnitude" then return math.sqrt(v.X * v.X + v.Y * v.Y) end
	if k == "Unit" or k == "unit" then local m = math.sqrt(v.X * v.X + v.Y * v.Y); return v2(v.X / m, v.Y / m) end
	if k == "Dot" then return function(a, b) return a.X * b.X + a.Y * b.Y end end
	if k == "Lerp" or k == "lerp" then return function(a, b, t) return v2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t) end end
	return nil
end
V2.__add = function(a, b) return v2(a.X + b.X, a.Y + b.Y) end
V2.__sub = function(a, b) return v2(a.X - b.X, a.Y - b.Y) end
V2.__mul = function(a, b)
	if type(a) == "number" then return v2(b.X * a, b.Y * a) end
	if type(b) == "number" then return v2(a.X * b, a.Y * b) end
	return v2(a.X * b.X, a.Y * b.Y)
end
V2.__div = function(a, b) if type(b) == "number" then return v2(a.X / b, a.Y / b) end return v2(a.X / b.X, a.Y / b.Y) end
V2.__unm = function(a) return v2(-a.X, -a.Y) end
V2.__eq = function(a, b) return a.X == b.X and a.Y == b.Y end
V2.__tostring = function(a) return string.format("%g, %g", a.X, a.Y) end
local Vector2 = { new = function(x, y) return v2(tonumber(x) or 0, tonumber(y) or 0) end }
Vector2.zero = v2(0, 0)
Vector2.one = v2(1, 1)

                                                                                
local function cf(x, y, z, a, b, c, d, e, f, g, h, i)
	return setmetatable({ x, y, z, a or 1, b or 0, c or 0, d or 0, e or 1, f or 0, g or 0, h or 0, i or 1 }, CF)
end
local function cfmul(A, B)
	local a1, a2, a3, a4, a5, a6, a7, a8, a9 = A[4], A[5], A[6], A[7], A[8], A[9], A[10], A[11], A[12]
	local b1, b2, b3, b4, b5, b6, b7, b8, b9 = B[4], B[5], B[6], B[7], B[8], B[9], B[10], B[11], B[12]
	return cf(
		A[1] + a1 * B[1] + a2 * B[2] + a3 * B[3],
		A[2] + a4 * B[1] + a5 * B[2] + a6 * B[3],
		A[3] + a7 * B[1] + a8 * B[2] + a9 * B[3],
		a1 * b1 + a2 * b4 + a3 * b7, a1 * b2 + a2 * b5 + a3 * b8, a1 * b3 + a2 * b6 + a3 * b9,
		a4 * b1 + a5 * b4 + a6 * b7, a4 * b2 + a5 * b5 + a6 * b8, a4 * b3 + a5 * b6 + a6 * b9,
		a7 * b1 + a8 * b4 + a9 * b7, a7 * b2 + a8 * b5 + a9 * b8, a7 * b3 + a8 * b6 + a9 * b9)
end
local function cfpoint(A, v)
	return v3(A[1] + A[4] * v.X + A[5] * v.Y + A[6] * v.Z, A[2] + A[7] * v.X + A[8] * v.Y + A[9] * v.Z,
		A[3] + A[10] * v.X + A[11] * v.Y + A[12] * v.Z)
end
local function cfvector(A, v)
	return v3(A[4] * v.X + A[5] * v.Y + A[6] * v.Z, A[7] * v.X + A[8] * v.Y + A[9] * v.Z, A[10] * v.X + A[11] * v.Y + A[12] * v.Z)
end
local function cfinv(A)
	local r1, r2, r3, r4, r5, r6, r7, r8, r9 = A[4], A[7], A[10], A[5], A[8], A[11], A[6], A[9], A[12]
	local x, y, z = A[1], A[2], A[3]
	return cf(-(r1 * x + r2 * y + r3 * z), -(r4 * x + r5 * y + r6 * z), -(r7 * x + r8 * y + r9 * z), r1, r2, r3, r4, r5, r6, r7, r8, r9)
end
local function cfquat(A)
	local m00, m01, m02, m10, m11, m12, m20, m21, m22 = A[4], A[5], A[6], A[7], A[8], A[9], A[10], A[11], A[12]
	local tr = m00 + m11 + m22
	local qw, qx, qy, qz
	if tr > 0 then
		local s = math.sqrt(tr + 1) * 2
		qw = 0.25 * s; qx = (m21 - m12) / s; qy = (m02 - m20) / s; qz = (m10 - m01) / s
	elseif m00 > m11 and m00 > m22 then
		local s = math.sqrt(1 + m00 - m11 - m22) * 2
		qw = (m21 - m12) / s; qx = 0.25 * s; qy = (m01 + m10) / s; qz = (m02 + m20) / s
	elseif m11 > m22 then
		local s = math.sqrt(1 + m11 - m00 - m22) * 2
		qw = (m02 - m20) / s; qx = (m01 + m10) / s; qy = 0.25 * s; qz = (m12 + m21) / s
	else
		local s = math.sqrt(1 + m22 - m00 - m11) * 2
		qw = (m10 - m01) / s; qx = (m02 + m20) / s; qy = (m12 + m21) / s; qz = 0.25 * s
	end
	return qx, qy, qz, qw
end
local function quatcf(x, y, z, qx, qy, qz, qw)
	local n = math.sqrt(qx * qx + qy * qy + qz * qz + qw * qw)
	if n == 0 then return cf(x, y, z) end
	qx, qy, qz, qw = qx / n, qy / n, qz / n, qw / n
	return cf(x, y, z,
		1 - 2 * (qy * qy + qz * qz), 2 * (qx * qy - qz * qw), 2 * (qx * qz + qy * qw),
		2 * (qx * qy + qz * qw), 1 - 2 * (qx * qx + qz * qz), 2 * (qy * qz - qx * qw),
		2 * (qx * qz - qy * qw), 2 * (qy * qz + qx * qw), 1 - 2 * (qx * qx + qy * qy))
end
local function cfangles(rx, ry, rz)
	local cx, sx, cy, sy, cz, sz = math.cos(rx), math.sin(rx), math.cos(ry), math.sin(ry), math.cos(rz), math.sin(rz)
	                   
	return cf(0, 0, 0,
		cy * cz, -cy * sz, sy,
		cx * sz + sx * sy * cz, cx * cz - sx * sy * sz, -sx * cy,
		sx * sz - cx * sy * cz, sx * cz + cx * sy * sz, cx * cy)
end
local function cflook(eye, target, up)
	up = up or v3(0, 1, 0)
	local f = v3unit(target - eye)
	if f.X ~= f.X then return cf(eye.X, eye.Y, eye.Z) end
	local r = V3m.Cross(f, up)
	if v3mag(r) < 1e-6 then r = V3m.Cross(f, v3(0, 0, 1)) end
	r = v3unit(r)
	local u = V3m.Cross(r, f)
	return cf(eye.X, eye.Y, eye.Z, r.X, u.X, -f.X, r.Y, u.Y, -f.Y, r.Z, u.Z, -f.Z)
end

local CFm = {}
function CFm.Inverse(a) return cfinv(a) end
function CFm.ToWorldSpace(a, b) return cfmul(a, b) end
function CFm.ToObjectSpace(a, b) return cfmul(cfinv(a), b) end
function CFm.PointToWorldSpace(a, v) return cfpoint(a, v) end
function CFm.PointToObjectSpace(a, v) return cfpoint(cfinv(a), v) end
function CFm.VectorToWorldSpace(a, v) return cfvector(a, v) end
function CFm.VectorToObjectSpace(a, v) return cfvector(cfinv(a), v) end
function CFm.GetComponents(a) return table.unpack(a, 1, 12) end
CFm.Components = CFm.GetComponents
function CFm.ToEulerAnglesXYZ(a)
	local ry = math.asin(math.clamp(a[6], -1, 1))
	local rx = math.atan2(-a[9], a[12])
	local rz = math.atan2(-a[5], a[4])
	return rx, ry, rz
end
CFm.toEulerAnglesXYZ = CFm.ToEulerAnglesXYZ
function CFm.ToOrientation(a)
	local rx = math.asin(math.clamp(-a[9], -1, 1))
	local ry = math.atan2(a[6], a[12])
	local rz = math.atan2(a[7], a[8])
	return rx, ry, rz
end
CFm.ToEulerAnglesYXZ = CFm.ToOrientation
function CFm.ToAxisAngle(a)
	local qx, qy, qz, qw = cfquat(a)
	local ang = 2 * math.acos(math.clamp(qw, -1, 1))
	local s = math.sqrt(1 - qw * qw)
	if s < 1e-6 then return v3(1, 0, 0), 0 end
	return v3(qx / s, qy / s, qz / s), ang
end
function CFm.Lerp(a, b, t)
	local ax, ay, az, aw = cfquat(a)
	local bx, by, bz, bw = cfquat(b)
	local d = ax * bx + ay * by + az * bz + aw * bw
	if d < 0 then bx, by, bz, bw, d = -bx, -by, -bz, -bw, -d end
	local s0, s1
	if d > 0.9995 then
		s0, s1 = 1 - t, t
	else
		local th = math.acos(d)
		local sn = math.sin(th)
		s0, s1 = math.sin((1 - t) * th) / sn, math.sin(t * th) / sn
	end
	return quatcf(a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t, a[3] + (b[3] - a[3]) * t,
		ax * s0 + bx * s1, ay * s0 + by * s1, az * s0 + bz * s1, aw * s0 + bw * s1)
end
function CFm.Orthonormalize(a) local qx, qy, qz, qw = cfquat(a); return quatcf(a[1], a[2], a[3], qx, qy, qz, qw) end
function CFm.FuzzyEq(a, b, eps)
	eps = eps or 1e-5
	for i = 1, 12 do if math.abs(a[i] - b[i]) > eps then return false end end
	return true
end

CF.__index = function(c, k)
	if k == "p" or k == "Position" or k == "position" then return v3(c[1], c[2], c[3]) end
	if k == "X" or k == "x" then return c[1] elseif k == "Y" or k == "y" then return c[2] elseif k == "Z" or k == "z" then return c[3] end
	if k == "lookVector" or k == "LookVector" then return v3(-c[6], -c[9], -c[12]) end
	if k == "RightVector" or k == "rightVector" or k == "XVector" then return v3(c[4], c[7], c[10]) end
	if k == "UpVector" or k == "upVector" or k == "YVector" then return v3(c[5], c[8], c[11]) end
	if k == "ZVector" then return v3(c[6], c[9], c[12]) end
	if k == "Rotation" then return cf(0, 0, 0, table.unpack(c, 4, 12)) end
	return CFm[k] or CFm[cap(k)]
end
CF.__mul = function(a, b)
	if getmetatable(b) == CF then return cfmul(a, b) end
	return cfpoint(a, b)
end
CF.__add = function(a, v) local c = table.clone(a); c[1] += v.X; c[2] += v.Y; c[3] += v.Z; return setmetatable(c, CF) end
CF.__sub = function(a, v) local c = table.clone(a); c[1] -= v.X; c[2] -= v.Y; c[3] -= v.Z; return setmetatable(c, CF) end

CF.__eq = function(a, b) for i = 1, 12 do if math.abs(a[i] - b[i]) > 1e-5 * math.max(1, math.abs(a[i])) then return false end end return true end
CF.__tostring = function(a)
	local t = {}
	for i = 1, 12 do t[i] = string.format("%g", a[i]) end
	return table.concat(t, ", ")
end

local CFrame = {}
function CFrame.new(...)
	local n = select("#", ...)
	local a, b, c = ...
	if n == 0 then return cf(0, 0, 0) end
	if n == 1 then return cf(a.X, a.Y, a.Z) end
	if n == 2 then return cflook(a, b) end
	if n == 3 then return cf(a, b, c) end
	if n == 7 then local x, y, z, qx, qy, qz, qw = ...; return quatcf(x, y, z, qx, qy, qz, qw) end
	return cf(...)
end
CFrame.identity = cf(0, 0, 0)
function CFrame.Angles(rx, ry, rz) return cfangles(rx or 0, ry or 0, rz or 0) end
CFrame.fromEulerAnglesXYZ = CFrame.Angles
function CFrame.fromEulerAnglesYXZ(rx, ry, rz)
	                   
	return cfmul(cfmul(cfangles(0, ry, 0), cfangles(rx, 0, 0)), cfangles(0, 0, rz))
end
CFrame.fromOrientation = CFrame.fromEulerAnglesYXZ
CFrame.fromEulerAngles = CFrame.Angles
function CFrame.fromAxisAngle(axis, ang)
	local u = v3unit(axis)
	local s = math.sin(ang / 2)
	return quatcf(0, 0, 0, u.X * s, u.Y * s, u.Z * s, math.cos(ang / 2))
end
function CFrame.lookAt(at, target, up) return cflook(at, target, up) end
function CFrame.fromMatrix(p, vx, vy, vz)
	vz = vz or V3m.Cross(vx, vy)
	return cf(p.X, p.Y, p.Z, vx.X, vy.X, vz.X, vx.Y, vy.Y, vz.Y, vx.Z, vy.Z, vz.Z)
end

local function c3(r, g, b) return setmetatable({ R = r or 0, G = g or 0, B = b or 0 }, C3) end
C3.__index = function(c, k)
	if k == "r" then return rawget(c, "R") elseif k == "g" then return rawget(c, "G") elseif k == "b" then return rawget(c, "B") end
	if k == "Lerp" or k == "lerp" then return function(a, b, t) return c3(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t) end end
	if k == "ToHSV" then
		return function(c)
			local mx, mn = math.max(c.R, c.G, c.B), math.min(c.R, c.G, c.B)
			local d = mx - mn
			local h = 0
			if d > 0 then
				if mx == c.R then h = ((c.G - c.B) / d) % 6 elseif mx == c.G then h = (c.B - c.R) / d + 2 else h = (c.R - c.G) / d + 4 end
				h /= 6
			end
			return h, mx == 0 and 0 or d / mx, mx
		end
	end
	if k == "ToHex" then return function(c) return string.format("%02x%02x%02x", c.R * 255, c.G * 255, c.B * 255) end end
	return nil
end
C3.__eq = function(a, b) return a.R == b.R and a.G == b.G and a.B == b.B end
C3.__tostring = function(c) return string.format("%g, %g, %g", c.R, c.G, c.B) end
local Color3 = {}
function Color3.new(r, g, b) return c3(tonumber(r) or 0, tonumber(g) or 0, tonumber(b) or 0) end
function Color3.fromRGB(r, g, b) return c3((r or 0) / 255, (g or 0) / 255, (b or 0) / 255) end
function Color3.fromHSV(h, s, v)
	local i = math.floor(h * 6)
	local f = h * 6 - i
	local p, q, t = v * (1 - s), v * (1 - f * s), v * (1 - (1 - f) * s)
	i %= 6
	if i == 0 then return c3(v, t, p) elseif i == 1 then return c3(q, v, p) elseif i == 2 then return c3(p, v, t)
	elseif i == 3 then return c3(p, q, v) elseif i == 4 then return c3(t, p, v) end
	return c3(v, p, q)
end
function Color3.toHSV(c) return C3.__index(c, "ToHSV")(c) end
function Color3.fromHex(hex)
	hex = string.gsub(hex, "#", "")
	return c3(tonumber(string.sub(hex, 1, 2), 16) / 255, tonumber(string.sub(hex, 3, 4), 16) / 255, tonumber(string.sub(hex, 5, 6), 16) / 255)
end

local bcCache = {}
local function bcFromInfo(n, name, r, g, b)
	local e = bcCache[n]
	if e then return e end
	e = setmetatable({ Number = n, Name = name, Color = c3(r, g, b), r = r, g = g, b = b }, BC)
	bcCache[n] = e
	return e
end
BC.__index = function(_, k) if k == "number" then return nil end return nil end
BC.__eq = function(a, b) return a.Number == b.Number end
BC.__tostring = function(b) return b.Name end
local BrickColor = {}
function BrickColor.new(a, g, b)
	if getmetatable(a) == C3 then return bcFromInfo(N.bc("c", a.R, a.G, a.B)) end
	if type(a) == "string" then return bcFromInfo(N.bc("s", a)) end
	if g ~= nil then return bcFromInfo(N.bc("c", a, g, b)) end
	return bcFromInfo(N.bc("n", tonumber(a) or 194))
end
function BrickColor.random() return bcFromInfo(N.bc("r")) end
BrickColor.Random = BrickColor.random
function BrickColor.palette(i) return bcFromInfo(N.bc("p", i)) end
for name, num in { White = 1, Gray = 194, DarkGray = 199, Black = 26, Red = 21, Yellow = 24, Green = 28, Blue = 23 } do
	BrickColor[name] = function() return bcFromInfo(N.bc("n", num)) end
end
local function bcNumber(n) return bcFromInfo(N.bc("n", n)) end

local function udim(s, o) return setmetatable({ Scale = s or 0, Offset = o or 0 }, UD) end
UD.__add = function(a, b) return udim(a.Scale + b.Scale, a.Offset + b.Offset) end
UD.__sub = function(a, b) return udim(a.Scale - b.Scale, a.Offset - b.Offset) end
UD.__eq = function(a, b) return a.Scale == b.Scale and a.Offset == b.Offset end
UD.__tostring = function(a) return a.Scale .. ", " .. a.Offset end
local UDim = { new = function(s, o) return udim(tonumber(s) or 0, tonumber(o) or 0) end }
local function udim2(xs, xo, ys, yo) return setmetatable({ X = udim(xs, xo), Y = udim(ys, yo) }, UD2) end
UD2.__index = function(u, k)
	if k == "Width" then return u.X elseif k == "Height" then return u.Y end
	if k == "Lerp" then
		return function(a, b, t)
			return udim2(a.X.Scale + (b.X.Scale - a.X.Scale) * t, a.X.Offset + (b.X.Offset - a.X.Offset) * t,
				a.Y.Scale + (b.Y.Scale - a.Y.Scale) * t, a.Y.Offset + (b.Y.Offset - a.Y.Offset) * t)
		end
	end
	return nil
end
UD2.__add = function(a, b) return udim2(a.X.Scale + b.X.Scale, a.X.Offset + b.X.Offset, a.Y.Scale + b.Y.Scale, a.Y.Offset + b.Y.Offset) end
UD2.__sub = function(a, b) return udim2(a.X.Scale - b.X.Scale, a.X.Offset - b.X.Offset, a.Y.Scale - b.Y.Scale, a.Y.Offset - b.Y.Offset) end
UD2.__eq = function(a, b) return a.X == b.X and a.Y == b.Y end
UD2.__tostring = function(a) return "{" .. tostring(a.X) .. "}, {" .. tostring(a.Y) .. "}" end
local UDim2 = {}
function UDim2.new(xs, xo, ys, yo)
	if getmetatable(xs) == UD then return udim2(xs.Scale, xs.Offset, xo.Scale, xo.Offset) end
	return udim2(tonumber(xs) or 0, tonumber(xo) or 0, tonumber(ys) or 0, tonumber(yo) or 0)
end
function UDim2.fromScale(x, y) return udim2(x, 0, y, 0) end
function UDim2.fromOffset(x, y) return udim2(0, x, 0, y) end

local function ray(o, d) return setmetatable({ Origin = o, Direction = d }, RAY) end
RAY.__index = function(r, k)
	if k == "Unit" or k == "unit" then return ray(r.Origin, v3unit(r.Direction)) end
	if k == "ClosestPoint" then
		return function(self, p)
			local u = v3unit(self.Direction)
			local t = math.max(0, V3m.Dot(p - self.Origin, u))
			return self.Origin + u * t
		end
	end
	if k == "Distance" then return function(self, p) return v3mag(p - RAY.__index(self, "ClosestPoint")(self, p)) end end
	return nil
end
local Ray = { new = function(o, d) return ray(o or v3(), d or v3()) end }

                                                                                       
do
	local R = {}
	R.__index = R
	R.__type = "Random"
	local function step(self)
		self.s = (self.s * 16807) % 2147483647
		return (self.s - 1) / 2147483646
	end
	local function new(seed)
		seed = seed or (os.clock() * 1000003 + math.random(1, 2147483000))
		local s = math.floor(math.abs(seed)) % 2147483646 + 1
		local r = setmetatable({ s = s }, R)
		step(r)
		return r
	end
	function R:NextNumber(a, b)
		if a == nil then return step(self) end
		return a + step(self) * (b - a)
	end
	function R:NextInteger(a, b) return math.min(b, math.floor(a + step(self) * (b - a + 1))) end
	function R:NextUnitVector()
		local z, t = step(self) * 2 - 1, step(self) * 2 * math.pi
		local k = math.sqrt(1 - z * z)
		return v3(k * math.cos(t), k * math.sin(t), z)
	end
	function R:Shuffle(t) for i = #t, 2, -1 do local j = self:NextInteger(1, i); t[i], t[j] = t[j], t[i] end end
	function R:Clone() return setmetatable({ s = self.s }, R) end
	GLOBALS.Random = { new = new }
end

                                                                                     
local ENUM_VALUES = {
	Material = { Plastic = 256, SmoothPlastic = 272, Neon = 288, Wood = 512, WoodPlanks = 528, Marble = 784, Slate = 800,
		Concrete = 816, Granite = 832, Brick = 848, Pebble = 864, Cobblestone = 880, CorrodedMetal = 1040, DiamondPlate = 1056,
		Foil = 1072, Metal = 1088, Grass = 1280, Sand = 1296, Fabric = 1312, Ice = 1536, Glass = 1568, ForceField = 1584 },
	PartType = { Ball = 0, Block = 1, Cylinder = 2 },
	SurfaceType = { Smooth = 0, Glue = 1, Weld = 2, Studs = 3, Inlet = 4, Universal = 5, Hinge = 6, Motor = 7, SteppingMotor = 8, SmoothNoOutlines = 10 },
	FormFactor = { Symmetric = 0, Brick = 1, Plate = 2, Custom = 3 },
	NormalId = { Right = 0, Top = 1, Back = 2, Left = 3, Bottom = 4, Front = 5 },
	HumanoidStateType = { FallingDown = 0, Ragdoll = 1, GettingUp = 2, Jumping = 3, Swimming = 4, Freefall = 5, Flying = 6,
		Landed = 7, Running = 8, RunningNoPhysics = 10, StrafingNoPhysics = 11, Climbing = 12, Seated = 13, PlatformStanding = 14,
		Dead = 15, Physics = 16, None = 18 },
	HumanoidRigType = { R6 = 0, R15 = 1 },
	ExplosionType = { NoCraters = 0, Craters = 1 },
	MeshType = { Head = 0, Torso = 1, Wedge = 2, Sphere = 3, Cylinder = 4, FileMesh = 5, Brick = 6, Prism = 7, Pyramid = 8, ParallelRamp = 9, RightAngleRamp = 10, CornerWedge = 11 },
	EasingStyle = { Linear = 0, Sine = 1, Back = 2, Quad = 3, Quart = 4, Quint = 5, Bounce = 6, Elastic = 7, Exponential = 8, Circular = 9, Cubic = 10 },
	EasingDirection = { In = 0, Out = 1, InOut = 2 },
	RaycastFilterType = { Blacklist = 0, Whitelist = 1, Exclude = 0, Include = 1 },
	KeyCode = {},
	UserInputType = {},
	FontWeight = { Thin = 100, ExtraLight = 200, Light = 300, Regular = 400, Medium = 500, SemiBold = 600, Bold = 700, ExtraBold = 800, Heavy = 900 },
	FontStyle = { Normal = 0, Italic = 1 },
	CameraType = { Fixed = 0, Attach = 1, Watch = 2, Track = 3, Follow = 4, Custom = 5, Scriptable = 6, Orbital = 7 },
}
local enumTypes = {}
local function enumType(name)
	local t = enumTypes[name]
	if t then return t end
	local items = {}
	-- 0.742's own values (API_ENUMS, from its API dump); ENUM_VALUES adds the deprecated aliases the dump leaves out.
	t = setmetatable({ _name = name, _items = items }, ET)
	for _, values in { API_ENUMS[name] or {}, ENUM_VALUES[name] or {} } do
		for itemName, value in values do
			if not items[itemName] then items[itemName] = setmetatable({ Name = itemName, Value = value, EnumType = t }, EI) end
		end
	end
	enumTypes[name] = t
	return t
end
ET.__index = function(t, k)
	if k == "GetEnumItems" then
		return function(self)
			local out = {}
			for _, it in rawget(self, "_items") do table.insert(out, it) end
			table.sort(out, function(a, b) return a.Value < b.Value end)
			return out
		end
	end
	local items = rawget(t, "_items")
	local it = items[k]
	if not it then
		it = setmetatable({ Name = k, Value = 0, EnumType = t }, EI)
		items[k] = it
	end
	return it
end
ET.__tostring = function(t) return rawget(t, "_name") end
EI.__tostring = function(e) return "Enum." .. rawget(e.EnumType, "_name") .. "." .. e.Name end
EI.__index = function(e, k) if k == "IsA" then return function(self, n) return rawget(self.EnumType, "_name") == n end end return nil end
local Enum = setmetatable({}, ENUMS)
ENUMS.__index = function(_, k) return enumType(k) end

local NR = {}
NR.__index = NR
local function numberRange(a, b) return setmetatable({ Min = a, Max = b or a }, NR) end
local function toHex(b) local s = buffer.tostring(b); return (string.gsub(s, ".", function(c) return string.format("%02X", string.byte(c)) end)) end
local function fromHex(h) return buffer.fromstring((string.gsub(h, "%x%x", function(p) return string.char(tonumber(p, 16)) end))) end
-- Font (TextLabel.FontFace and friends). It crosses to the C# side as { __font = { family, weight, style } }, the shape
-- the client's state bridge turns back into a Font.
local FT = { __type = "Font" }
local FONT_WEIGHTS = { Thin = 100, ExtraLight = 200, Light = 300, Regular = 400, Medium = 500, SemiBold = 600, Bold = 700,
	ExtraBold = 800, Heavy = 900 }
local function fontWeight(w)
	if getmetatable(w) == EI then return w end
	if type(w) == "number" then for name, value in FONT_WEIGHTS do if value == w then return Enum.FontWeight[name] end end end
	return Enum.FontWeight.Regular
end
local function fontStyle(s)
	if getmetatable(s) == EI then return s end
	if s == 1 or s == "Italic" then return Enum.FontStyle.Italic end
	return Enum.FontStyle.Normal
end
local function font(family, weight, style)
	if type(family) ~= "string" then error("Font.new: family must be a string", 3) end
	return setmetatable({ _family = family, _weight = fontWeight(weight), _style = fontStyle(style) }, FT)
end
FT.__index = function(f, k)
	if k == "Family" then return rawget(f, "_family")
	elseif k == "Weight" then return rawget(f, "_weight")
	elseif k == "Style" then return rawget(f, "_style")
	elseif k == "Bold" then return rawget(f, "_weight").Value >= 600 end
	error(tostring(k) .. " is not a valid member of Font", 2)
end
FT.__newindex = function(f, k, v)
	if k == "Family" then rawset(f, "_family", tostring(v))
	elseif k == "Weight" then rawset(f, "_weight", fontWeight(v))
	elseif k == "Style" then rawset(f, "_style", fontStyle(v))
	elseif k == "Bold" then rawset(f, "_weight", v and Enum.FontWeight.Bold or Enum.FontWeight.Regular)
	else error(tostring(k) .. " is not a valid member of Font", 2) end
end
FT.__eq = function(a, b)
	return rawget(a, "_family") == rawget(b, "_family") and rawget(a, "_weight") == rawget(b, "_weight") and rawget(a, "_style") == rawget(b, "_style")
end
FT.__tostring = function(f)
	return "Font { Family = " .. rawget(f, "_family") .. ", Weight = " .. rawget(f, "_weight").Name .. ", Style = " .. rawget(f, "_style").Name .. " }"
end
-- Enum.Font -> Font, copied from 0.742's own table (RobloxStudioBeta.exe .rdata, file offset 0x8c85050: value, name, family, weight, style).
local FONT_OF_ENUM = {
	Legacy = { "LegacyArial", 400, 0 },
	Arial = { "Arial", 400, 0 },
	ArialBold = { "Arial", 700, 0 },
	SourceSans = { "SourceSansPro", 400, 0 },
	SourceSansBold = { "SourceSansPro", 700, 0 },
	SourceSansLight = { "SourceSansPro", 300, 0 },
	SourceSansItalic = { "SourceSansPro", 400, 1 },
	Bodoni = { "AccanthisADFStd", 400, 0 },
	Garamond = { "Guru", 400, 0 },
	Cartoon = { "ComicNeueAngular", 400, 0 },
	Code = { "Inconsolata", 400, 0 },
	Highway = { "HighwayGothic", 400, 0 },
	SciFi = { "Zekton", 400, 0 },
	Arcade = { "PressStart2P", 400, 0 },
	Fantasy = { "Balthazar", 400, 0 },
	Antique = { "RomanAntique", 400, 0 },
	SourceSansSemibold = { "SourceSansPro", 600, 0 },
	Gotham = { "GothamSSm", 400, 0 },
	GothamMedium = { "GothamSSm", 500, 0 },
	GothamBold = { "GothamSSm", 700, 0 },
	GothamBlack = { "GothamSSm", 900, 0 },
	AmaticSC = { "AmaticSC", 400, 0 },
	Bangers = { "Bangers", 400, 0 },
	Creepster = { "Creepster", 400, 0 },
	DenkOne = { "DenkOne", 400, 0 },
	Fondamento = { "Fondamento", 400, 0 },
	FredokaOne = { "FredokaOne", 400, 0 },
	GrenzeGotisch = { "GrenzeGotisch", 400, 0 },
	IndieFlower = { "IndieFlower", 400, 0 },
	JosefinSans = { "JosefinSans", 400, 0 },
	Jura = { "Jura", 400, 0 },
	Kalam = { "Kalam", 400, 0 },
	LuckiestGuy = { "LuckiestGuy", 400, 0 },
	Merriweather = { "Merriweather", 400, 0 },
	Michroma = { "Michroma", 400, 0 },
	Nunito = { "Nunito", 400, 0 },
	Oswald = { "Oswald", 400, 0 },
	PatrickHand = { "PatrickHand", 400, 0 },
	PermanentMarker = { "PermanentMarker", 400, 0 },
	Roboto = { "Roboto", 400, 0 },
	RobotoCondensed = { "RobotoCondensed", 400, 0 },
	RobotoMono = { "RobotoMono", 400, 0 },
	Sarpanch = { "Sarpanch", 400, 0 },
	SpecialElite = { "SpecialElite", 400, 0 },
	TitilliumWeb = { "TitilliumWeb", 400, 0 },
	Ubuntu = { "Ubuntu", 400, 0 },
	BuilderSans = { "BuilderSans", 400, 0 },
	BuilderSansMedium = { "BuilderSans", 500, 0 },
	BuilderSansBold = { "BuilderSans", 700, 0 },
	BuilderSansExtraBold = { "BuilderSans", 800, 0 },
	Arimo = { "Arimo", 400, 0 },
	ArimoBold = { "Arimo", 700, 0 },
}
local Font = {
	new = function(family, weight, style) return font(family, weight, style) end,
	fromName = function(name, weight, style)
		if type(name) ~= "string" or name == "" or string.find(name, "[^%w_%-]") then
			error("Name passed to Font.fromName must only contain alphanumeric characters, underscores, and hyphens.", 2)
		end
		return font("rbxasset://fonts/families/" .. name .. ".json", weight, style)
	end,
	fromId = function(id, weight, style)
		id = tonumber(id) or 0
		if id < 1 then error("ID passed to Font.fromId must be greater than zero.", 2) end
		return font("rbxassetid://" .. string.format("%d", id), weight, style)
	end,
	fromEnum = function(item)
		local row = item and FONT_OF_ENUM[item.Name]
		if not row then error("Enum.Font.Unknown can't be passed to Font.fromEnum", 2) end
		return font("rbxasset://fonts/families/" .. row[1] .. ".json", row[2], row[3])
	end,
}

local TYPES = { [NR] = "NumberRange", [V3] = "Vector3", [V2] = "Vector2", [CF] = "CFrame", [C3] = "Color3", [BC] = "BrickColor", [UD] = "UDim",
	[UD2] = "UDim2", [RAY] = "Ray", [EI] = "EnumItem", [ET] = "Enum", [ENUMS] = "Enums", [FT] = "Font" }
TYPES[getmetatable(GLOBALS.Random.new(0))] = "Random"

                                                                                                               
            
                                                                                                               

local InstMT = { __type = "Instance", __metatable = "The metatable is locked" }
__setinstmt(InstMT)
local proxies = {}
local classOf = {}
local idOf = __proxyid

local function wrap(id)
	if id == nil then return nil end
	local p = proxies[id]
	if p then return p end
	p = __mkproxy(id)
	proxies[id] = p
	return p
end

local function isInstance(v) return rawtypeof(v) == "Instance" end

function GLOBALS.typeof(v)
	if type(v) == "table" then
		local t = TYPES[getmetatable(v)]
		if t then return t end
	end
	return rawtypeof(v)
end
local typeof = GLOBALS.typeof

                                                                                                               
                                                                     
function GLOBALS.type(v)
	local t = type(v)
	if t == "table" then
		local name = TYPES[getmetatable(v)]
		if name then return name == "Vector3" and "vector" or "userdata" end
	end
	return t
end

                                                     
local function enc(out, v)
	local n = out.n
	local tv = type(v)
	if v == nil then out[n + 1] = "z"; out.n = n + 1
	elseif tv == "boolean" then out[n + 1] = "b"; out[n + 2] = v; out.n = n + 2
	elseif tv == "number" then out[n + 1] = "n"; out[n + 2] = v; out.n = n + 2
	elseif tv == "string" then out[n + 1] = "s"; out[n + 2] = v; out.n = n + 2
	elseif tv == "buffer" then out[n + 1] = "bf"; out[n + 2] = toHex(v); out.n = n + 2
	elseif tv == "userdata" then
		local id = idOf(v)
		if id then out[n + 1] = "i"; out[n + 2] = id; out.n = n + 2 else out[n + 1] = "z"; out.n = n + 1 end
	elseif tv == "table" then
		local mt = getmetatable(v)
		if mt == V3 then out[n + 1] = "v3"; out[n + 2] = v.X; out[n + 3] = v.Y; out[n + 4] = v.Z; out.n = n + 4
		elseif mt == CF then
			out[n + 1] = "cf"
			for i = 1, 12 do out[n + 1 + i] = v[i] end
			out.n = n + 13
		elseif mt == C3 then out[n + 1] = "c3"; out[n + 2] = v.R; out[n + 3] = v.G; out[n + 4] = v.B; out.n = n + 4
		elseif mt == BC then out[n + 1] = "bc"; out[n + 2] = v.Number; out.n = n + 2
		elseif mt == NR then out[n + 1] = "nr"; out[n + 2] = v.Min; out[n + 3] = v.Max; out.n = n + 3
		elseif mt == V2 then out[n + 1] = "v2"; out[n + 2] = v.X; out[n + 3] = v.Y; out.n = n + 3
		elseif mt == UD2 then out[n + 1] = "u2"; out[n + 2] = v.X.Scale; out[n + 3] = v.X.Offset; out[n + 4] = v.Y.Scale; out[n + 5] = v.Y.Offset; out.n = n + 5
		elseif mt == UD then out[n + 1] = "u1"; out[n + 2] = v.Scale; out[n + 3] = v.Offset; out.n = n + 3
		elseif mt == FT then
			enc(out, { __font = { rawget(v, "_family"), rawget(v, "_weight").Value, rawget(v, "_style").Value } })
		elseif mt == RAY then
			-- Rays reach the engine as { Origin, Direction } (FindPartOnRay and friends); without this they arrived as nil.
			enc(out, { Origin = rawget(v, "Origin"), Direction = rawget(v, "Direction") })
		elseif mt == EI then out[n + 1] = "e"; out[n + 2] = v.Value; out[n + 3] = rawget(v.EnumType, "_name"); out.n = n + 3
		elseif mt == nil then
			local count = 0
			for _ in v do count += 1 end
			out[n + 1] = "t"; out[n + 2] = count; out.n = n + 2
			for k, val in v do enc(out, k); enc(out, val) end
		else out[n + 1] = "z"; out.n = n + 1 end
	else
		out[n + 1] = "z"; out.n = n + 1
	end
end

local function dec(a, i)
	local tag = a[i]
	if tag == "z" or tag == nil then return nil, i + 1
	elseif tag == "b" or tag == "n" or tag == "s" then return a[i + 1], i + 2
	elseif tag == "i" then return wrap(a[i + 1]), i + 2
	elseif tag == "v3" then return v3(a[i + 1], a[i + 2], a[i + 3]), i + 4
	elseif tag == "cf" then return cf(table.unpack(a, i + 1, i + 12)), i + 13
	elseif tag == "c3" then return c3(a[i + 1], a[i + 2], a[i + 3]), i + 4
	elseif tag == "bc" then return bcNumber(a[i + 1]), i + 2
	elseif tag == "v2" then return v2(a[i + 1], a[i + 2]), i + 3
	elseif tag == "nr" then return numberRange(a[i + 1], a[i + 2]), i + 3
	elseif tag == "bf" then return fromHex(a[i + 1]), i + 2
	elseif tag == "u2" then return udim2(a[i + 1], a[i + 2], a[i + 3], a[i + 4]), i + 5
	elseif tag == "u1" then return udim(a[i + 1], a[i + 2]), i + 3
	elseif tag == "e" then
		                                                                                   
		local value, name = a[i + 1], a[i + 2]
		if name == "" or name == nil then return value, i + 3 end
		local kind = Enum[name]
		for _, item in kind:GetEnumItems() do
			if item.Value == value then return item, i + 3 end
		end
		local item = kind[tostring(value)]
		item.Value = value
		return item, i + 3
	elseif tag == "t" then
		local count = a[i + 1]
		local t = {}
		local j = i + 2
		for _ = 1, count do
			local k, v
			k, j = dec(a, j)
			v, j = dec(a, j)
			if k ~= nil then t[k] = v end
		end
		if count == 1 and type(t.__font) == "table" then return font(t.__font[1], t.__font[2], t.__font[3]), j end
		return t, j
	end
	return nil, i + 1
end

local function decAll(a, i)
	local out, n = {}, 0
	while i <= a.n do
		local v
		v, i = dec(a, i)
		n += 1
		out[n] = v
	end
	return table.unpack(out, 1, n)
end

local function encArgs(prefix, ...)
	local out = prefix
	local args = table.pack(...)
	for k = 1, args.n do enc(out, args[k]) end
	return out
end

                                                                                                               
            
                                                                                                               

local threadScript = setmetatable({}, { __mode = "k" })
local closeFns = {}                                                                      
local deadScripts = {}
local scriptConns = {}
local sleepers = {}
local deferred = {}

local function scriptLabel(sid)
	if not sid then return "?" end
	local ok, name = pcall(N.fullname, sid)
	return ok and name or tostring(sid)
end

local function resume(co, ...)
	if coroutine.status(co) ~= "suspended" then return end
	local sid = threadScript[co]
	if sid and deadScripts[sid] then return end
	local ok, err = coroutine.resume(co, ...)
	if not ok then
		N.log(2, scriptLabel(sid) .. ": " .. tostring(err) .. "\n" .. debug.traceback(co))
	end
end

local function spawnThread(fn, sid, ...)
	local co = coroutine.create(fn)
	threadScript[co] = sid
	resume(co, ...)
	return co
end

local function currentScript()
	return threadScript[coroutine.running()]
end

local function sleep(t)
	t = tonumber(t) or 0
	if t < 1 / 60 then t = 1 / 60 end
	local co = coroutine.running()
	local t0 = now
	table.insert(sleepers, { co = co, at = now + t })
	coroutine.yield()
	return now - t0, now
end

local function delayCall(t, fn, ...)
	local sid = currentScript()
	local args = table.pack(...)
	local co = coroutine.create(function()
		sleep(t)
		fn(table.unpack(args, 1, args.n))
	end)
	threadScript[co] = sid
	resume(co)
	return co
end

GLOBALS.wait = function(t) return sleep(t) end
GLOBALS.Wait = GLOBALS.wait
GLOBALS.delay = function(t, fn) delayCall(t, fn) end
GLOBALS.Delay = GLOBALS.delay
GLOBALS.spawn = function(fn) local sid = currentScript(); table.insert(deferred, { fn = fn, sid = sid }) end
GLOBALS.Spawn = GLOBALS.spawn
GLOBALS.tick = function() return N.epoch() end
GLOBALS.time = function() return now end
GLOBALS.elapsedTime = function() return now end
GLOBALS.ElapsedTime = GLOBALS.elapsedTime
GLOBALS.print = function(...) log(0, ...) end
GLOBALS.warn = function(...) log(1, ...) end
GLOBALS.printidentity = function() log(0, "Current identity is 2") end
GLOBALS.version = function() return "0.742.0.7421053" end
GLOBALS.settings = function() return setmetatable({}, { __index = function() return setmetatable({}, { __index = function() return nil end }) end }) end
GLOBALS.UserSettings = GLOBALS.settings
GLOBALS.stats = function() return nil end

local task = {}
function task.wait(t) return sleep(t or 0) end
function task.spawn(fn, ...)
	if type(fn) == "thread" then resume(fn, ...) return fn end
	return spawnThread(fn, currentScript(), ...)
end
function task.defer(fn, ...)
	local args = table.pack(...)
	local co = type(fn) == "thread" and fn or coroutine.create(fn)
	if type(fn) ~= "thread" then threadScript[co] = currentScript() end
	table.insert(deferred, { co = co, args = args })
	return co
end
function task.delay(t, fn, ...) return delayCall(t, fn, ...) end
function task.cancel(co)
	for i = #sleepers, 1, -1 do if sleepers[i].co == co then table.remove(sleepers, i) end end
	pcall(coroutine.close, co)
end
function task.synchronize() end
function task.desynchronize() end
GLOBALS.task = task

                                                                                                               
          
                                                                                                               

local Signal = {}
Signal.__index = Signal
Signal.__type = "RBXScriptSignal"
local Connection = {}
Connection.__index = Connection
Connection.__type = "RBXScriptConnection"

local function newSignal(onConnect)
	return setmetatable({ _c = {}, _w = {}, _onconnect = onConnect }, Signal)
end

function Signal:Connect(fn)
	if type(fn) ~= "function" then error("Attempt to connect failed: Passed value is not a function", 2) end
	local sid = currentScript()
	local c = setmetatable({ _s = self, _fn = fn, _sid = sid, Connected = true }, Connection)
	table.insert(self._c, c)
	if sid then
		local list = scriptConns[sid]
		if not list then list = {}; scriptConns[sid] = list end
		table.insert(list, c)
	end
	if self._onconnect then
		local f = self._onconnect
		self._onconnect = nil
		f()
	end
	return c
end
Signal.connect = Signal.Connect
Signal.ConnectParallel = Signal.Connect
function Signal:Once(fn)
	local c
	c = self:Connect(function(...)
		c:Disconnect()
		fn(...)
	end)
	return c
end
function Signal:Wait()
	if self._onconnect then
		local f = self._onconnect
		self._onconnect = nil
		f()
	end
	table.insert(self._w, coroutine.running())
	return coroutine.yield()
end
Signal.wait = Signal.Wait
function Signal:Fire(...)
	if #self._w > 0 then
		local w = self._w
		self._w = {}
		for _, co in w do resume(co, ...) end
	end
	if #self._c > 0 then
		for _, c in table.clone(self._c) do
			if c.Connected then spawnThread(c._fn, c._sid, ...) end
		end
	end
end
function Connection:Disconnect()
	if not self.Connected then return end
	self.Connected = false
	local list = self._s._c
	for i = #list, 1, -1 do if list[i] == self then table.remove(list, i) break end end
end
Connection.disconnect = Connection.Disconnect

TYPES[Signal] = "RBXScriptSignal"
TYPES[Connection] = "RBXScriptConnection"

local EVENTS = {}
for _, e in { "Touched", "TouchEnded", "Changed", "ChildAdded", "ChildRemoved", "DescendantAdded", "DescendantRemoving",
	"AncestryChanged", "Destroying", "Activated", "Deactivated", "Equipped", "Unequipped", "Died", "HealthChanged", "Running",
	"Jumping", "StateChanged", "FreeFalling", "Climbing", "GettingUp", "Seated", "MoveToFinished", "PlayerAdded",
	"PlayerRemoving", "CharacterAdded", "CharacterRemoving", "CharacterAppearanceLoaded", "Chatted", "OnServerEvent",
	"Event", "MouseClick", "RightMouseClick", "MouseHoverEnter", "MouseHoverLeave", "Stepped", "Heartbeat", "RenderStepped",
	"PreSimulation", "PostSimulation", "PreAnimation", "PreRender", "Hit", "Ended", "Played", "Paused", "Resumed", "Stopped",
	"Triggered", "TriggerEnded", "PromptShown", "PromptHidden", "Selected", "Deselected", "Idled", "Close",
	"DidLoop", "Completed", "KeyframeReached", "PlayerChatted", "PlayerMembershipChanged", "PromptGamePassPurchaseFinished",
	"PromptProductPurchaseFinished", "PromptPurchaseFinished", "PromptTriggered", "PromptTriggerEnded",
	"PromptButtonHoldBegan", "PromptButtonHoldEnded" } do
	EVENTS[e] = true
end

-- Events the engine defines for a class or its superclasses (API_CLASSES comes from 0.742's API dump, prepended by
-- ScriptRuntime.LoadPrelude). On a server most never fire (GUI input), but scripts can still index and connect them.
local apiEventCache = {}
local function apiEvent(cls, name)
	local known = apiEventCache[cls]
	if not known then
		known = {}
		local c = cls
		while c and API_CLASSES[c] do
			local row = API_CLASSES[c]
			for i = 2, #row do known[row[i]] = true end
			c = row[1]
		end
		apiEventCache[cls] = known
	end
	return known[name] == true
end

-- Whether a class (or a superclass) has a function or callback with this name in 0.742's API (API_FUNCS, prepended
-- with API_CLASSES).
local apiFunctionCache = {}
local function apiFunction(cls, name)
	local known = apiFunctionCache[cls]
	if not known then
		known = {}
		local c = cls
		while c and API_CLASSES[c] do
			local own = API_FUNCS[c]
			if own then for n in own do known[n] = true end end
			c = API_CLASSES[c][1]
		end
		apiFunctionCache[cls] = known
	end
	return known[name] == true
end

local signals = {}
local function instSignal(id, name)
	local s = signals[id]
	if not s then s = {}; signals[id] = s end
	local sig = s[name]
	if not sig then
		sig = newSignal(function() N.listen(id, name) end)
		s[name] = sig
	end
	return sig
end

                                                                                                               
                   
                                                                                                               

local callbacks = {}
local startReceipts -- set by the MarketplaceService block (ProcessReceipt)
local attributes = {}
local copyState, copyTags, answerInvoke
local function sendState(id, kind, name, value)                                        
	local out = { id, kind, name, n = 3 }
	enc(out, value)
	N.state(table.unpack(out, 1, out.n))
end
local M = {}

local function check(self, method)
	local id = idOf(self)
	if not id then error("Expected ':' not '.' calling member function " .. method, 3) end
	return id
end

local function list(ids)
	local out = {}
	for i, id in ids do out[i] = wrap(id) end
	return out
end

function M.FindFirstChild(self, name, recursive)
	return wrap(N.find(check(self, "FindFirstChild"), tostring(name), recursive == true))
end
function M.FindFirstChildOfClass(self, cls)
	for _, id in N.children(check(self, "FindFirstChildOfClass")) do
		if N.cls(id) == cls then return wrap(id) end
	end
	return nil
end
function M.FindFirstChildWhichIsA(self, cls, recursive)
	local function scan(pid)
		for _, id in N.children(pid) do
			if N.isa(id, cls) then return id end
			if recursive then local r = scan(id); if r then return r end end
		end
		return nil
	end
	return wrap(scan(check(self, "FindFirstChildWhichIsA")))
end
function M.FindFirstAncestor(self, name)
	local p = N.parent(check(self, "FindFirstAncestor"))
	while p do
		if N.name(p) == name then return wrap(p) end
		p = N.parent(p)
	end
	return nil
end
function M.FindFirstAncestorOfClass(self, cls)
	local p = N.parent(check(self, "FindFirstAncestorOfClass"))
	while p do
		if N.cls(p) == cls then return wrap(p) end
		p = N.parent(p)
	end
	return nil
end
function M.FindFirstAncestorWhichIsA(self, cls)
	local p = N.parent(check(self, "FindFirstAncestorWhichIsA"))
	while p do
		if N.isa(p, cls) then return wrap(p) end
		p = N.parent(p)
	end
	return nil
end
function M.GetChildren(self) return list(N.children(check(self, "GetChildren"))) end
M.children = M.GetChildren
function M.GetDescendants(self)
	local out = {}
	local function scan(pid)
		for _, id in N.children(pid) do
			table.insert(out, wrap(id))
			scan(id)
		end
	end
	scan(check(self, "GetDescendants"))
	return out
end
function M.WaitForChild(self, name, timeout)
	local id = check(self, "WaitForChild")
	local c = N.find(id, tostring(name), false)
	if c then return wrap(c) end
	local t0 = now
	local warned = false
	while true do
		sleep(0)
		c = N.find(id, tostring(name), false)
		if c then return wrap(c) end
		if timeout and now - t0 >= timeout then return nil end
		if not timeout and not warned and now - t0 > 5 then
			warned = true
			log(1, "Infinite yield possible on '" .. N.fullname(id) .. ":WaitForChild(\"" .. tostring(name) .. "\")'")
		end
	end
end
function M.IsA(self, cls) return N.isa(check(self, "IsA"), cls) end
function M.IsDescendantOf(self, other)
	local target = other and idOf(other)
	local p = N.parent(check(self, "IsDescendantOf"))
	while p do
		if p == target then return true end
		p = N.parent(p)
	end
	return false
end
function M.IsAncestorOf(self, other) return other ~= nil and M.IsDescendantOf(other, self) end
function M.Clone(self)
	local made = wrap(N.clone(check(self, "Clone")))
	if made then copyState(self, made) end
	return made
end
function M.Destroy(self) N.destroy(check(self, "Destroy")) end
function M.Remove(self) N.setparent(check(self, "Remove"), nil) end
function M.ClearAllChildren(self)
	for _, id in N.children(check(self, "ClearAllChildren")) do N.destroy(id) end
end
function M.GetFullName(self) return N.fullname(check(self, "GetFullName")) end
function M.GetPropertyChangedSignal(self, prop)
	local id = check(self, "GetPropertyChangedSignal")
	return instSignal(id, "Changed:" .. tostring(prop))
end
                                                                       
function copyState(from, to)
	local a = attributes[idOf(from)]
	if a then
		attributes[idOf(to)] = table.clone(a)
		for name, value in a do sendState(idOf(to), "a", name, value) end
	end
	copyTags(from, to)
	local before, after = from:GetChildren(), to:GetChildren()
	local j = 1
	for _, child in before do
		local twin = after[j]
		if twin and twin.Name == child.Name and twin.ClassName == child.ClassName then copyState(child, twin); j += 1 end
	end
end
                                                                                         
local function attributeStore(self, method)
	local id = check(self, method)
	local a = attributes[id]
	if not a then
		a = table.clone(self.ServerAttributes)
		attributes[id] = a
	end
	return a
end
function M.GetAttribute(self, name)
	return attributeStore(self, "GetAttribute")[name]
end
function M.SetAttribute(self, name, value)
	local id = check(self, "SetAttribute")
	local a = attributeStore(self, "SetAttribute")
	a[name] = value
	sendState(id, "a", name, value)
	local s = signals[id] and signals[id]["Attr:" .. name]
	if s then s:Fire() end
end
function M.GetAttributes(self) return table.clone(attributeStore(self, "GetAttributes")) end
function M.GetAttributeChangedSignal(self, name) return instSignal(check(self, "GetAttributeChangedSignal"), "Attr:" .. name) end
function M.GetService(self, name)
	local id = N.service(tostring(name))
	if not id then error("'" .. tostring(name) .. "' is not a valid Service name", 2) end
	return wrap(id)
end
M.FindService = function(self, name) return wrap(N.service(tostring(name))) end
M.service = M.GetService
function M.Fire(self, ...)
	local id = check(self, "Fire")
	local s = signals[id] and signals[id].Event
	if s then s:Fire(...) end
end
function M.Invoke(self, ...)
	local id = check(self, "Invoke")
	local cb = callbacks[id]
	-- Like Roblox, an Invoke before OnInvoke is set waits for the callback (a script that sets it later).
	while not cb do
		sleep(1 / 30)
		cb = callbacks[id]
	end
	return cb(...)
end
function M.FireClient(self, player, ...)
	local id = check(self, "FireClient")
	if not player or not idOf(player) then error("FireClient: player argument must be a Player", 2) end
	local out = encArgs({ id, idOf(player), n = 2 }, ...)
	N.fire(table.unpack(out, 1, out.n))
end
function M.FireAllClients(self, ...)
	local id = check(self, "FireAllClients")
	local out = encArgs({ id, 0, n = 2 }, ...)
	N.fire(table.unpack(out, 1, out.n))
end
function M.FireServer() error("FireServer can only be called from the client", 2) end
local function invokeClientSend(remote, player, number, ...)
	local out = encArgs({ remote, player, number, n = 3 }, ...)
	return N.invokeclient(table.unpack(out, 1, out.n))
end
local invocations, invocationCount = {}, 0
function M.InvokeClient(self, player, ...)
	local id = check(self, "InvokeClient")
	if not player or not idOf(player) then error("InvokeClient: player argument must be a Player", 2) end
	invocationCount += 1
	local number, co = invocationCount, coroutine.running()
	invocations[number] = co
	if not invokeClientSend(id, idOf(player), number, ...) then
		invocations[number] = nil
		error("InvokeClient: the player does not have this RemoteFunction", 2)
	end
	delayCall(30, function()
		if invocations[number] then invocations[number] = nil; resume(co, false, "InvokeClient timed out") end
	end)
	local results = table.pack(coroutine.yield())
	if not results[1] then error(tostring(results[2]), 2) end
	return table.unpack(results, 2, results.n)
end
function answerInvoke(number, ok, ...)
	local co = invocations[number]
	if co then invocations[number] = nil; resume(co, ok, ...) end
end
function M.InvokeServer() error("InvokeServer can only be called from the client", 2) end
function M.AddItem(self, item, lifetime)
	if not item then return end
	local id = idOf(item)
	if not id then return end
	delayCall(tonumber(lifetime) or 10, function() pcall(N.destroy, id) end)
end
M.addItem = M.AddItem
-- AnimationTracks played by server scripts (NPCs, or any Animator a server script drives). Like Roblox, they replicate to
-- every player (Animator.OnCombinedUpdate, as a client sends its own character's tracks), and they keep time on the
-- server: Length, Looped and Priority come from the animation asset, and Stopped, Ended, DidLoop, KeyframeReached and
-- marker signals fire as the track plays. Players who join later get the tracks still playing.
local playingTracks = setmetatable({}, { __mode = "k" }) -- track -> animator
do
	local function animatorFor(self)
		if self:IsA("Animator") then return self end
		local a = self:FindFirstChildOfClass("Animator")
		if not a and (self:IsA("Humanoid") or self:IsA("AnimationController")) then
			a = GLOBALS.Instance.new("Animator")
			a.Parent = self
		end
		return a
	end
	local function priorityItem(value)
		for _, item in Enum.AnimationPriority:GetEnumItems() do if item.Value == value then return item end end
		return Enum.AnimationPriority.Action
	end
	local joinHooked = false
	local function hookJoins()
		if joinHooked then return end
		joinHooked = true
		GLOBALS.game:GetService("Players").PlayerAdded:Connect(function(player)
			sleep(3)
			for track, animator in pairs(playingTracks) do
				if track.IsPlaying and animator.Parent then track:_send(true, 0, 34, idOf(player)) end
			end
		end)
	end
	function M.LoadAnimation(self, anim)
		if typeof(anim) ~= "Instance" or not anim:IsA("Animation") then error("Unable to cast value to Object", 2) end
		local animator = animatorFor(self)
		local url = tostring(anim.AnimationId or "")
		local assetId = tonumber(string.match(url, "[?&][iI][dD]=(%d+)")) or tonumber(string.match(url, "(%d+)%s*$"))
		local state = { ClassName = "AnimationTrack", Name = anim.Name, Animation = anim, IsPlaying = false, Speed = 1, Length = 0,
			TimePosition = 0, WeightCurrent = 0, WeightTarget = 1, Looped = false, Priority = Enum.AnimationPriority.Action }
		local userSet, info, generation, fade = {}, nil, 0, 0.1
		local markers = {}
		local track = setmetatable({}, {
			__index = state,
			__newindex = function(t, k, v)
				state[k] = v
				userSet[k] = true
				if (k == "Looped" or k == "Priority") and state.IsPlaying then t:_send(true, fade, 160) end
			end,
			__tostring = function() return state.Name end,
		})
		state.Stopped, state.Ended, state.DidLoop, state.KeyframeReached = newSignal(), newSignal(), newSignal(), newSignal()
		local function loadInfo()
			if info ~= nil or not assetId then return end
			local json = N.animinfo(assetId)
			while json == false do sleep(0.05); json = N.animinfo(assetId) end
			info = json and M.JSONDecode(nil, json) or false
			if info then
				state.Length = info.length or 0
				if not userSet.Looped then state.Looped = info.loop == true end
				if not userSet.Priority then state.Priority = priorityItem(info.priority or 2) end
			end
		end
		task.spawn(loadInfo)
		function state._send(_, playing, fadeTime, mask, onlyPlayer)
			if not animator or not animator.Parent then return end
			N.animtrack(idOf(animator), url, playing, fadeTime or 0.1, playing and state.WeightTarget or 0, state.Speed,
				state.TimePosition, state.Priority.Value, state.Looped, mask, onlyPlayer)
		end
		function state.Play(_, fadeTime, weight, speed)
			fadeTime = tonumber(fadeTime) or 0.1
			generation += 1
			local gen = generation
			fade = fadeTime
			state.WeightTarget = tonumber(weight) or 1
			state.Speed = tonumber(speed) or 1
			state.TimePosition = 0
			state.IsPlaying = true
			state.WeightCurrent = state.WeightTarget
			playingTracks[track] = animator
			hookJoins()
			if animator then instSignal(idOf(animator), "AnimationPlayed"):Fire(track) end
			task.spawn(function()
				-- give a just-made Animator a frame to replicate, and the asset a moment to arrive
				local waited = 0
				while info == nil and waited < 1 do sleep(0.05); waited += 0.05 end
				if gen ~= generation then return end
				track:_send(true, fadeTime, 34)
				if not info or (info.length or 0) <= 0 then return end
				local last = os.clock()
				while gen == generation and state.IsPlaying do
					sleep(0)
					local now = os.clock()
					local from = state.TimePosition
					local to = from + (now - last) * state.Speed
					last = now
					for _, k in info.keyframes or {} do
						if k.t > from and k.t <= to and k.name ~= "Keyframe" then state.KeyframeReached:Fire(k.name) end
					end
					for _, m in info.markers or {} do
						if m.t > from and m.t <= to and markers[m.name] then markers[m.name]:Fire(m.value) end
					end
					if to >= info.length then
						if state.Looped then
							state.TimePosition = to % info.length
							state.DidLoop:Fire()
						else
							state.TimePosition = info.length
							state.IsPlaying = false
							state.WeightCurrent = 0
							playingTracks[track] = nil
							state.Stopped:Fire()
							state.Ended:Fire()
							return
						end
					else
						state.TimePosition = to
					end
				end
			end)
		end
		function state.Stop(_, fadeTime)
			if not state.IsPlaying then return end
			fadeTime = tonumber(fadeTime) or 0.1
			generation += 1
			state.IsPlaying = false
			state.WeightCurrent = 0
			playingTracks[track] = nil
			track:_send(false, fadeTime, 160)
			state.Stopped:Fire()
			task.delay(fadeTime, function() state.Ended:Fire() end)
		end
		function state.AdjustSpeed(_, s)
			state.Speed = tonumber(s) or 1
			if state.IsPlaying then track:_send(true, fade, 160) end
		end
		function state.AdjustWeight(_, w, fadeTime)
			state.WeightTarget = tonumber(w) or 1
			state.WeightCurrent = state.WeightTarget
			if state.IsPlaying then track:_send(true, tonumber(fadeTime) or 0.1, 160) end
		end
		function state.GetMarkerReachedSignal(_, name)
			markers[name] = markers[name] or newSignal()
			return markers[name]
		end
		function state.GetTimeOfKeyframe(_, name)
			loadInfo()
			for _, k in (info and info.keyframes) or {} do if k.name == name then return k.t end end
			error("Could not find a keyframe by that name!", 2)
		end
		function state.GetParameter() return nil end
		function state.SetParameter() end
		function state.IsA(_, c) return c == "AnimationTrack" or c == "Instance" end
		function state.Destroy() track:Stop(0) end
		return track
	end
	-- Animator/Humanoid:GetPlayingAnimationTracks(): the server-played tracks still playing on it.
	function M.GetPlayingAnimationTracks(self)
		local animator = self:IsA("Animator") and self or self:FindFirstChildOfClass("Animator")
		local out = {}
		for track, a in pairs(playingTracks) do if a == animator and track.IsPlaying then table.insert(out, track) end end
		return out
	end
	function M.StepAnimations() end
	function M.ApplyJointVelocities() end
end
function M.GetPlayers(self) return list(N.players()) end
M.getPlayers = M.GetPlayers
-- Teams:GetTeams() (0.742 API): the Team children of Teams, in order.
function M.GetTeams(self)
	local out = {}
	for _, c in M.GetChildren(self) do if M.IsA(c, "Team") then out[#out + 1] = c end end
	return out
end
function M.GetPlayerFromCharacter(self, char)
	if not char then return nil end
	local cid = idOf(char)
	for _, pid in N.players() do
		local f, tag, v = N.get(pid, "Character")
		if f and v == cid then return wrap(pid) end
	end
	return nil
end
M.playerFromCharacter = M.GetPlayerFromCharacter
M.PlayerFromCharacter = M.GetPlayerFromCharacter
function M.GetPlayerByUserId(self, uid)
	for _, pid in N.players() do
		local f, tag, v = N.get(pid, "UserId")
		if f and v == uid then return wrap(pid) end
	end
	return nil
end
function M.GetChildrenOfClass(self, cls)
	local out = {}
	for _, id in N.children(check(self, "GetChildren")) do if N.cls(id) == cls then table.insert(out, wrap(id)) end end
	return out
end
function M.GetMouse() return nil end
function M.GetDebugId(self) return tostring(check(self, "GetDebugId")) end
function M.IsLoaded() return true end

                                                                                                               
                                                                                                               
                                                                                                  
                                                                                                               
do
	local escapes = { ['"'] = '\\"', ["\\"] = "\\\\", ["\b"] = "\\b", ["\f"] = "\\f", ["\n"] = "\\n", ["\r"] = "\\r", ["\t"] = "\\t" }
	local function quote(s) return '"' .. string.gsub(s, '[%c"\\]', function(c) return escapes[c] or string.format("\\u%04x", string.byte(c)) end) .. '"' end
	local function encode(v, out, depth)
		if depth > 100 then error("Cannot convert nested data to JSON") end
		local kind = type(v)
		if v == nil then table.insert(out, "null")
		elseif kind == "boolean" then table.insert(out, tostring(v))
		elseif kind == "number" then
			if v ~= v or v == math.huge or v == -math.huge then table.insert(out, "null")
			elseif v % 1 == 0 and math.abs(v) < 2 ^ 53 then table.insert(out, string.format("%.0f", v))
			else table.insert(out, string.format("%.17g", v)) end
		elseif kind == "string" then table.insert(out, quote(v))
		elseif kind == "table" then
			local n = #v
			local count = 0
			for _ in pairs(v) do count += 1 end
			if n > 0 and count == n then
				table.insert(out, "[")
				for i = 1, n do if i > 1 then table.insert(out, ",") end encode(v[i], out, depth + 1) end
				table.insert(out, "]")
			else
				table.insert(out, "{")
				local first = true
				for k, item in pairs(v) do
					if not first then table.insert(out, ",") end
					first = false
					table.insert(out, quote(tostring(k)) .. ":")
					encode(item, out, depth + 1)
				end
				table.insert(out, "}")
			end
		else error("Cannot store a " .. typeof(v) .. " in a data store") end
	end
	local function toJson(v) local out = {}; encode(v, out, 0); return table.concat(out) end

	local function fromJson(s)
		local at = 1
		local function skip() at = string.find(s, "[^ \t\r\n]", at) or #s + 1 end
		local function fail() error("invalid JSON at " .. at) end
		local function str()
			at += 1
			local parts = {}
			while true do
				local stop = string.find(s, '["\\]', at) or fail()
				table.insert(parts, string.sub(s, at, stop - 1))
				if string.sub(s, stop, stop) == '"' then at = stop + 1; return table.concat(parts) end
				local e = string.sub(s, stop + 1, stop + 1)
				at = stop + 2
				if e == "u" then
					local code = tonumber(string.sub(s, at, at + 3), 16) or fail()
					at += 4
					if code >= 0xD800 and code < 0xDC00 and string.sub(s, at, at + 1) == "\\u" then
						local low = tonumber(string.sub(s, at + 2, at + 5), 16) or fail()
						code = 0x10000 + (code - 0xD800) * 0x400 + (low - 0xDC00)
						at += 6
					end
					table.insert(parts, utf8.char(code))
				else
					table.insert(parts, ({ b = "\b", f = "\f", n = "\n", r = "\r", t = "\t" })[e] or e)
				end
			end
		end
		local function value(depth)
			if depth > 100 then fail() end
			skip()
			local c = string.sub(s, at, at)
			if c == '"' then return str() end
			if c == "{" or c == "[" then
				local out, close, index = {}, c == "{" and "}" or "]", 0
				at += 1
				skip()
				if string.sub(s, at, at) == close then at += 1; return out end
				while true do
					skip()
					if c == "{" then
						local key = str()
						skip()
						if string.sub(s, at, at) ~= ":" then fail() end
						at += 1
						out[key] = value(depth + 1)
					else
						index += 1
						out[index] = value(depth + 1)
					end
					skip()
					local sep = string.sub(s, at, at)
					at += 1
					if sep == close then return out end
					if sep ~= "," then fail() end
				end
			end
			for word, result in pairs({ ["true"] = true, ["false"] = false }) do
				if string.sub(s, at, at + #word - 1) == word then at += #word; return result end
			end
			if string.sub(s, at, at + 3) == "null" then at += 4; return nil end
			local first, last = string.find(s, "^-?%d+%.?%d*[eE]?[+-]?%d*", at)
			if not first then fail() end
			at = last + 1
			return tonumber(string.sub(s, first, last))
		end
		return value(0)
	end

	local memory = {}
	local function load(id)
		local text = N.dataread(id)
		if text then
			local ok, data = pcall(fromJson, text)
			if ok and type(data) == "table" then return data end
			error("DataStore is unreadable", 3)                                                 
		end
		return memory[id] and fromJson(memory[id]) or {}
	end
	local function save(id, data)
		local text = toJson(data)
		memory[id] = text
		N.datawrite(id, text)
	end
	local function info(entry)
		return {
			Version = tostring(entry.t or 0), CreatedTime = (entry.c or entry.t or 0) * 1000, UpdatedTime = (entry.t or 0) * 1000,
			GetUserIds = function() return entry.u or {} end,
			GetMetadata = function() return entry.m or {} end,
		}
	end
	local function put(data, key, value, userIds, metadata)
		local old = data[key]
		data[key] = { v = value, u = userIds, m = metadata, t = os.time(), c = old and old.c or os.time() }
		return data[key]
	end
	local function checkKey(key)
		if type(key) == "number" then key = string.format("%.0f", key) end                                          
		assert(type(key) == "string" and #key > 0 and #key <= 50, "DataStore keys are strings of 1 to 50 characters")
		return key
	end

	-- Every call is a request on Roblox, so it always yields (scripts rely on that: a queue that waits for its result).
	local function request() sleep(0) end

	local Store = {}
	Store.__index = Store
	function Store:GetAsync(key)
		key = checkKey(key)
		request()
		local entry = load(self.id)[key]
		if not entry then return nil end
		return entry.v, info(entry)
	end
	function Store:SetAsync(key, value, userIds, options)
		key = checkKey(key)
		request()
		local data = load(self.id)
		local entry = put(data, key, value, userIds, nil)
		save(self.id, data)
		return info(entry).Version
	end
	function Store:UpdateAsync(key, transform)
		key = checkKey(key)
		request()
		local old = load(self.id)[key]
		local copy = old and load(self.id)[key]
		local value, userIds, metadata = transform(copy and copy.v, copy and info(copy))
		if value == nil then
			if old then return old.v, info(old) end
			return nil
		end
		local fresh = load(self.id)
		local entry = put(fresh, key, value, userIds, metadata)
		save(self.id, fresh)
		return entry.v, info(entry)
	end
	function Store:RemoveAsync(key)
		key = checkKey(key)
		request()
		local data = load(self.id)
		local old = data[key]
		data[key] = nil
		save(self.id, data)
		if not old then return nil end
		return old.v, info(old)
	end
	function Store:IncrementAsync(key, delta)
		return self:UpdateAsync(key, function(value) return (value or 0) + (delta or 1) end)
	end
	function Store:GetSortedAsync(ascending, pageSize, minValue, maxValue)
		request()
		local rows = {}
		for key, entry in pairs(load(self.id)) do
			if type(entry.v) == "number" and (not minValue or entry.v >= minValue) and (not maxValue or entry.v <= maxValue) then
				table.insert(rows, { key = key, value = entry.v })
			end
		end
		table.sort(rows, function(a, b)
			if a.value == b.value then return a.key < b.key end
			if ascending then return a.value < b.value end
			return a.value > b.value
		end)
		local size, at = math.clamp(pageSize or 50, 1, 100), 1
		local pages = { IsFinished = #rows <= size }
		function pages:GetCurrentPage()
			local page = {}
			for i = at, math.min(at + size - 1, #rows) do table.insert(page, rows[i]) end
			return page
		end
		function pages:AdvanceToNextPageAsync()
			assert(not self.IsFinished, "no pages left")
			at += size
			self.IsFinished = at + size > #rows
		end
		return pages
	end
	Store.OnUpdate = function() return { Disconnect = function() end } end
	-- ListKeysAsync(prefix, pageSize): DataStoreKey items ({ KeyName }) in key order, in pages.
	local function listPages(rows, pageSize)
		local size, at = math.clamp(tonumber(pageSize) or 50, 1, 100), 1
		local pages = { IsFinished = #rows <= size }
		function pages:GetCurrentPage()
			local page = {}
			for i = at, math.min(at + size - 1, #rows) do table.insert(page, rows[i]) end
			return page
		end
		function pages:AdvanceToNextPageAsync()
			assert(not self.IsFinished, "no pages left")
			request()
			at += size
			self.IsFinished = at + size > #rows
		end
		return pages
	end
	function Store:ListKeysAsync(prefix, pageSize)
		request()
		prefix = prefix and tostring(prefix) or ""
		local keys = {}
		for key in pairs(load(self.id)) do
			if key:sub(1, #prefix) == prefix then table.insert(keys, key) end
		end
		table.sort(keys)
		for i, key in keys do keys[i] = { KeyName = key, ClassName = "DataStoreKey" } end
		return listPages(keys, pageSize)
	end
	-- One version per key (the latest), like a store whose older versions have expired.
	function Store:ListVersionsAsync(key)
		key = checkKey(key)
		request()
		local entry = load(self.id)[key]
		if not entry then return listPages({}, 1) end
		local i = info(entry)
		return listPages({ { Version = i.Version, CreatedTime = i.CreatedTime, IsDeleted = false, ClassName = "DataStoreObjectVersionInfo" } }, 1)
	end
	function Store:GetVersionAsync(key, version)
		key = checkKey(key)
		request()
		local entry = load(self.id)[key]
		if not entry or (version and tostring(version) ~= tostring(entry.t or 0)) then return nil end
		return entry.v, info(entry)
	end
	function Store:RemoveVersionAsync() request() end

	local function store(kind, name, scope)
		return setmetatable({ id = kind .. "/" .. tostring(name) .. "/" .. tostring(scope or "global") }, Store)
	end
	function M.GetDataStore(_, name, scope) return store("data", name, scope) end
	function M.GetGlobalDataStore() return store("global", "", nil) end
	function M.GetOrderedDataStore(_, name, scope) return store("ordered", name, scope) end
	function M.GetRequestBudgetForRequestType() return 1000 end
	function M.JSONEncode(_, value) return toJson(value) end
	function Store.SetExperimentalFeatures() end
	function M.SetExperimentalFeatures() end
	function M.JSONDecode(_, text) return fromJson(text) end
end

                                                                                                       
do
	local groups = { Default = true }
	function M.RegisterCollisionGroup(_, name) groups[name] = true end
	M.CreateCollisionGroup = M.RegisterCollisionGroup
	function M.UnregisterCollisionGroup(_, name) groups[name] = nil end
	function M.IsCollisionGroupRegistered(_, name) return groups[name] == true end
	local apart = {}
	local function pair(a, b) if a > b then a, b = b, a end return a .. "\0" .. b end
	function M.CollisionGroupSetCollidable(_, a, b, collidable) apart[pair(a, b)] = collidable == false or nil end
	function M.CollisionGroupsAreCollidable(_, a, b) return apart[pair(a, b)] == nil end
	function M.SetPartCollisionGroup(_, part, name) part.CollisionGroup = name end
end

                                                                                                                   
                               
local function bounce(t)
	if t < 1 / 2.75 then return 7.5625 * t * t
	elseif t < 2 / 2.75 then t -= 1.5 / 2.75; return 7.5625 * t * t + 0.75
	elseif t < 2.5 / 2.75 then t -= 2.25 / 2.75; return 7.5625 * t * t + 0.9375 end
	t -= 2.625 / 2.75
	return 7.5625 * t * t + 0.984375
end
local easeIn = {
	Linear = function(t) return t end,
	Sine = function(t) return 1 - math.cos(t * math.pi / 2) end,
	Quad = function(t) return t * t end,
	Cubic = function(t) return t ^ 3 end,
	Quart = function(t) return t ^ 4 end,
	Quint = function(t) return t ^ 5 end,
	Exponential = function(t) return t == 0 and 0 or 2 ^ (10 * (t - 1)) end,
	Circular = function(t) return 1 - math.sqrt(1 - t * t) end,
	Back = function(t) return t * t * (2.70158 * t - 1.70158) end,
	Bounce = function(t) return 1 - bounce(1 - t) end,
	Elastic = function(t) if t == 0 or t == 1 then return t end return -(2 ^ (10 * (t - 1))) * math.sin((t - 1.075) * (2 * math.pi) / 0.3) end,
}
local function ease(info, t)
	local style = info and info.EasingStyle and info.EasingStyle.Name or "Quad"
	local direction = info and info.EasingDirection and info.EasingDirection.Name or "Out"
	local f = easeIn[style] or easeIn.Linear
	if direction == "In" then return f(t) elseif direction == "Out" then return 1 - f(1 - t) end
	if t < 0.5 then return f(t * 2) / 2 end
	return 1 - f((1 - t) * 2) / 2
end
function M.GetValue(_, alpha, style, direction)
	return ease({ EasingStyle = style, EasingDirection = direction }, math.clamp(alpha, 0, 1))
end
-- One value between from and to at alpha a, the way TweenService interpolates each type. Types it can't blend
-- (bool, string, EnumItem, Instance) hold the start value and take the goal at the end.
local function blend(from, to, a)
	local kind = typeof(to)
	if kind == "number" then return from + (to - from) * a end
	if kind == "Vector3" or kind == "Vector2" or kind == "Color3" or kind == "CFrame" or kind == "UDim2" then return from:Lerp(to, a) end
	if kind == "UDim" then return udim(from.Scale + (to.Scale - from.Scale) * a, from.Offset + (to.Offset - from.Offset) * a) end
	if kind == "NumberRange" then return numberRange(from.Min + (to.Min - from.Min) * a, from.Max + (to.Max - from.Max) * a) end
	return a >= 1 and to or from
end
-- Like Roblox, a tween that starts on a property cancels the tween already playing that property of that instance.
local tweening = setmetatable({}, { __mode = "k" })
function M.Create(_, instance, info, goal)
	if type(goal) ~= "table" then error("Unable to cast to Dictionary", 2) end
	info = info or GLOBALS.TweenInfo.new()
	for key, to in pairs(goal) do
		local ok, current = pcall(function() return instance[key] end)
		if not ok then error(tostring(key) .. " is not a valid member of " .. instance.ClassName, 2) end
		if current ~= nil and typeof(current) ~= typeof(to) and not (type(current) == "number" and type(to) == "number") then
			error("TweenService:Create property named '" .. tostring(key) .. "' cannot be tweened due to type mismatch (property is a '"
				.. typeof(current) .. "', but given type is '" .. typeof(to) .. "')", 2)
		end
	end
	local completed = newSignal()
	local run = 0
	local elapsed, cycle = 0, 0                      -- progress kept across Pause
	local from
	local tween = { Instance = instance, TweenInfo = info, Completed = completed, PlaybackState = Enum.PlaybackState.Begin,
		ClassName = "Tween", Name = "Tween" }
	local function finish(state)
		tween.PlaybackState = state
		local owned = tweening[instance]
		if owned then for key in pairs(goal) do if owned[key] == tween then owned[key] = nil end end end
		completed:Fire(state)
	end
	function tween:Play()
		if tween.PlaybackState == Enum.PlaybackState.Playing or tween.PlaybackState == Enum.PlaybackState.Delayed then return end
		run += 1
		local mine = run
		local resuming = tween.PlaybackState == Enum.PlaybackState.Paused
		if not resuming then elapsed, cycle, from = 0, 0, nil end
		local owned = tweening[instance] or {}
		tweening[instance] = owned
		for key in pairs(goal) do
			local other = owned[key]
			if other and other ~= tween and other.PlaybackState ~= Enum.PlaybackState.Completed then other:Cancel() end
			owned[key] = tween
		end
		task.spawn(function()
			local duration = math.max(info.Time or 1, 0)
			local delay = info.DelayTime or 0
			local repeats = info.RepeatCount or 0
			local reverses = info.Reverses == true
			while true do
				if elapsed == 0 and delay > 0 then
					tween.PlaybackState = Enum.PlaybackState.Delayed
					local waitedFrom = os.clock()
					while mine == run and os.clock() - waitedFrom < delay do task.wait() end
					if mine ~= run then return end
				end
				tween.PlaybackState = Enum.PlaybackState.Playing
				if not from then
					from = {}
					for key in pairs(goal) do from[key] = instance[key] end
				end
				local legs = reverses and 2 or 1
				local total = duration * legs
				local last = os.clock() - elapsed
				while mine == run and elapsed < total do
					local t = duration <= 0 and 1 or elapsed / duration
					local alpha = (reverses and t > 1) and (2 - t) or math.min(t, 1)
					local a = ease(info, math.clamp(alpha, 0, 1))
					for key, to in pairs(goal) do
						local start = from[key]
						if start ~= nil then instance[key] = blend(start, to, a) end
					end
					-- 30 steps a second: smooth on clients, and big games run many server tweens at once.
					task.wait(1 / 30)
					elapsed = os.clock() - last
				end
				if mine ~= run then return end
				for key, to in pairs(goal) do instance[key] = reverses and from[key] or to end
				cycle += 1
				if repeats >= 0 and cycle > repeats then break end
				elapsed = 0
			end
			finish(Enum.PlaybackState.Completed)
		end)
	end
	function tween:Pause()
		if tween.PlaybackState ~= Enum.PlaybackState.Playing and tween.PlaybackState ~= Enum.PlaybackState.Delayed then return end
		run += 1
		tween.PlaybackState = Enum.PlaybackState.Paused
	end
	function tween:Cancel()
		local state = tween.PlaybackState
		run += 1
		elapsed, cycle, from = 0, 0, nil
		if state == Enum.PlaybackState.Playing or state == Enum.PlaybackState.Delayed or state == Enum.PlaybackState.Paused then
			finish(Enum.PlaybackState.Cancelled)
		end
	end
	function tween:Destroy() run += 1 end
	function tween:IsA(c) return c == "Tween" or c == "TweenBase" or c == "Instance" end
	return tween
end

-- GuiObject:TweenPosition / TweenSize / TweenSizeAndPosition (0.742): returns whether the tween started; a running one
-- on the same object blocks a new one unless override is true. The callback gets Enum.TweenStatus.Completed or Canceled.
do
	local guiTweens = setmetatable({}, { __mode = "k" })
	local function enumOf(kind, v, default)
		if v == nil then return Enum[kind][default] end
		if type(v) == "string" then return Enum[kind][v] end
		if type(v) == "number" then
			for _, item in Enum[kind]:GetEnumItems() do if item.Value == v then return item end end
			return Enum[kind][default]
		end
		return v
	end
	local function guiTween(self, goal, dir, style, time, override, callback)
		if not self:IsA("GuiObject") then error("TweenPosition is not a valid member of " .. self.ClassName, 3) end
		local current = guiTweens[self]
		if current and current.PlaybackState == Enum.PlaybackState.Playing then
			if not override then return false end
			current:Cancel()
		end
		local info = GLOBALS.TweenInfo.new(tonumber(time) or 1, enumOf("EasingStyle", style, "Quad"), enumOf("EasingDirection", dir, "Out"))
		local tween = M.Create(nil, self, info, goal)
		guiTweens[self] = tween
		tween.Completed:Connect(function(state)
			if guiTweens[self] == tween then guiTweens[self] = nil end
			if type(callback) == "function" then
				task.spawn(callback, state == Enum.PlaybackState.Completed and Enum.TweenStatus.Completed or Enum.TweenStatus.Canceled)
			end
		end)
		tween:Play()
		return true
	end
	function M.TweenPosition(self, position, dir, style, time, override, callback)
		return guiTween(self, { Position = position }, dir, style, time, override, callback)
	end
	function M.TweenSize(self, size, dir, style, time, override, callback)
		return guiTween(self, { Size = size }, dir, style, time, override, callback)
	end
	function M.TweenSizeAndPosition(self, size, position, dir, style, time, override, callback)
		return guiTween(self, { Size = size, Position = position }, dir, style, time, override, callback)
	end
end

                                      
function M.GenerateGUID(_, wrap)
	local guid = string.gsub("xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx", "[xy]", function(c) return string.format("%X", c == "x" and math.random(0, 15) or math.random(8, 11)) end)
	return wrap == false and guid or "{" .. guid .. "}"
end
function M.IsStudio() return false end
function M.GetServerTimeNow() return N.epoch() end

                                                                                                     
do
	local tags = {}                              
	local indexed = false
	local added, removed = {}, {}
	local function store(inst)
		if typeof(inst) ~= "Instance" then error("Argument 1 missing or nil", 4) end
		local set = tags[inst]
		if not set then
			set = {}
			for name in string.gmatch(inst.ServerTags or "", "%Z+") do set[name] = true end
			tags[inst] = set
		end
		return set
	end
	local function signal(map, tag)
		map[tag] = map[tag] or newSignal()
		return map[tag]
	end
	local function change(inst, tag, on)
		local set = store(inst)
		if (set[tag] == true) == on then return end
		set[tag] = on or nil
		sendState(idOf(inst), "g", tag, on)
		local s = (on and added or removed)[tag]
		if s then s:Fire(inst) end
	end
	local function pick(self, a, b) if b == nil then return self, a end return a, b end
	function M.AddTag(self, a, b) local inst, tag = pick(self, a, b); change(inst, tag, true) end
	function M.RemoveTag(self, a, b) local inst, tag = pick(self, a, b); change(inst, tag, false) end
	function M.HasTag(self, a, b) local inst, tag = pick(self, a, b); return store(inst)[tag] == true end
	function M.GetTags(self, inst)
		local out = {}
		for tag in pairs(store(inst or self)) do table.insert(out, tag) end
		return out
	end
	function M.GetTagged(_, tag)
		if not indexed then
			indexed = true
			for _, id in N.savedtagged() do store(wrap(id)) end
		end
		local out = {}
		for inst, set in pairs(tags) do
			if set[tag] and N.parent(idOf(inst)) then table.insert(out, inst) end
		end
		return out
	end
	function M.GetInstanceAddedSignal(_, tag) return signal(added, tag) end
	function M.GetInstanceRemovedSignal(_, tag) return signal(removed, tag) end
	function copyTags(from, to)
		for tag in pairs(store(from)) do change(to, tag, true) end
	end
end
function M.IsRunning() return true end
function M.IsRunMode() return false end
function M.IsServer() return true end
function M.IsClient() return false end
-- Nothing renders on the server. Some libraries bind a render step when required anywhere.
function M.BindToRenderStep() end
function M.UnbindFromRenderStep() end

                                                           
do
	local topics = {}
	function M.SubscribeAsync(_, topic, callback)
		local list = topics[topic] or {}
		topics[topic] = list
		list[callback] = true
		return { Connected = true, Disconnect = function() list[callback] = nil end }
	end
	function M.PublishAsync(_, topic, data)
		for callback in pairs(topics[topic] or {}) do task.defer(callback, { Data = data, Sent = os.time() }) end
	end
end
function M.GetUserInfosByUserIdsAsync(_, ids)
	local out = {}
	for _, id in ipairs(ids) do table.insert(out, { Id = id, Username = "Player", DisplayName = "Player", HasVerifiedBadge = false }) end
	return out
end
function M.BindToClose(self, fn)
	assert(type(fn) == "function", "BindToClose needs a function")
	table.insert(closeFns, { fn = fn, sid = currentScript() })
end
function M.SetPrimaryPartCFrame(self, c) M.PivotTo(self, c) end
function M.GetScale(self)
	local ok, scale = pcall(function() return self.ScaleFactor end)
	return (ok and type(scale) == "number" and scale > 0) and scale or 1
end
function M.ScaleTo(self, scale)
	assert(type(scale) == "number" and scale > 0, "scale must be a positive number")
	local factor = scale / M.GetScale(self)
	if factor == 1 then return end
	local pivot = M.GetPivot(self)
	for _, part in self:GetDescendants() do
		if part:IsA("BasePart") then
			local rel = pivot:ToObjectSpace(part.CFrame)
			part.Size = part.Size * factor
			part.CFrame = pivot * (rel + rel.Position * (factor - 1))
		end
	end
	self.ScaleFactor = scale
end
                                              
for _, name in { "FireLogEvent", "FireEvent", "FireCustomEvent", "FireInGameEconomyEvent", "FirePlayerProgressionEvent",
	"LogCustomEvent", "LogEconomyEvent", "LogFunnelStepEvent", "LogOnboardingFunnelStepEvent", "LogProgressionEvent",
	"LogProgressionStartEvent", "LogProgressionCompleteEvent", "LogProgressionFailEvent" } do
	if not M[name] then M[name] = function() end end
end
                                                          
function M.UserOwnsGamePassAsync() return false end
function M.PlayerOwnsAsset() return false end
                                                         
function M.AwardBadge(_, userId, badgeId)
	userId, badgeId = tonumber(userId), tonumber(badgeId)
	if not userId or not badgeId then error("Invalid badgeId", 2) end
	local awarded, err = N.badgeaward(userId, badgeId)
	if err then
		-- A badge this site doesn't have (an uploaded game's Roblox badge): warn and award nothing, so the rest of the
		-- script (often the player's whole setup) still runs.
		if tostring(err):find("404") then
			log(1, ("AwardBadge: badge %d doesn't exist on this site"):format(badgeId))
			return false
		end
		error(err, 2)
	end
	return awarded
end
function M.UserHasBadgeAsync(_, userId, badgeId)
	local has = N.badgehas(tonumber(userId) or 0, tonumber(badgeId) or 0)
	if has == nil then error("UserHasBadgeAsync: Internal error.", 2) end
	return has
end
M.UserHasBadge = M.UserHasBadgeAsync
function M.CheckUserBadgesAsync(_, userId, badgeIds)
	if type(badgeIds) ~= "table" then error("CheckUserBadgesAsync: badgeIds must be an array", 2) end
	local owned = {}
	for _, id in badgeIds do
		if N.badgehas(tonumber(userId) or 0, tonumber(id) or 0) then table.insert(owned, id) end
	end
	return owned
end
function M.GetBadgeInfoAsync(_, badgeId)
	local text = N.badgeinfo(tonumber(badgeId) or 0)
	if not text then error("The badgeId " .. tostring(badgeId) .. " is invalid", 2) end
	local info = fromJson(text)
	return {
		Name = info.name, Description = info.description, IconImageId = info.iconImageId or 0, IsEnabled = info.enabled ~= false,
	}
end
                                                                                  
local function filtered(text) return N.filtertext(tostring(text or "")) end
function M.FilterStringAsync(self, text, fromUserId, context)
	if type(text) ~= "string" then error("Argument 1 missing or nil", 2) end
	                                                                               
	if type(fromUserId) == "userdata" then return filtered(text) end
	local clean = filtered(text)
	local result = { ClassName = "TextFilterResult", Name = "TextFilterResult" }
	function result.GetChatForUserAsync() return clean end
	function result.GetNonChatStringForBroadcastAsync() return clean end
	function result.GetNonChatStringForUserAsync() return clean end
	function result.IsA(_, c) return c == "TextFilterResult" or c == "Instance" end
	function result.Destroy() end
	return result
end
function M.FilterStringForBroadcast(_, text) return filtered(text) end
                                       
function M.GetUserThumbnailAsync(_, userId, kind, size)
	local px = tonumber(string.match(tostring(size), "(%d+)x%d+")) or 420
	local shape = string.find(tostring(kind), "HeadShot") and "AvatarHeadShot" or (string.find(tostring(kind), "Bust") and "AvatarBust" or "Avatar")
	return string.format("rbxthumb://type=%s&id=%.0f&w=%d&h=%d", shape, userId, px, px), true
end
function M.GetNameFromUserIdAsync(self, userId)
	for _, player in M.GetPlayers(self) do
		if player.UserId == userId then return player.Name end
	end
	local name = N.username(tonumber(userId) or 0)
	if name then return name end
	error("Players:GetNameFromUserIdAsync() failed: Unknown user")
end
                                                 
function M.GetUserIdFromNameAsync(self, name)
	for _, player in M.GetPlayers(self) do
		if string.lower(player.Name) == string.lower(tostring(name)) then return player.UserId end
	end
	local id = N.userid(tostring(name))
	if id then return id end
	error("Players:GetUserIdFromNameAsync() failed: Unknown user")
end

                                               
do
	local maps, queues = {}, {}
	local function map()
		local items, m = {}, {}
		local function live(key) local it = items[key]; if it and it.expires <= os.clock() then items[key] = nil; return nil end return it end
		function m:GetAsync(key) local it = live(key); return it and it.value, it and it.sortKey end
		function m:SetAsync(key, value, expiration, sortKey)
			local had = live(key) ~= nil
			items[key] = { value = value, sortKey = sortKey, expires = os.clock() + (tonumber(expiration) or 0) }
			return not had
		end
		function m:RemoveAsync(key) items[key] = nil end
		function m:UpdateAsync(key, transform, expiration)
			local it = live(key)
			local value, sortKey = transform(it and it.value, it and it.sortKey)
			if value ~= nil then m:SetAsync(key, value, expiration, sortKey) end
			return value, sortKey
		end
		function m:GetRangeAsync(_, count)
			local out = {}
			for key in pairs(items) do local it = live(key); if it then table.insert(out, { key = key, value = it.value, sortKey = it.sortKey }) end end
			table.sort(out, function(x, y) return x.key < y.key end)
			while #out > (count or 100) do table.remove(out) end
			return out
		end
		return m
	end
	function M.GetSortedMap(_, name) maps[name] = maps[name] or map(); return maps[name] end
	function M.GetHashMap(_, name) maps["#" .. name] = maps["#" .. name] or map(); return maps["#" .. name] end
	function M.GetQueue(_, name)
		if queues[name] then return queues[name] end
		local list, reads, count, q = {}, {}, 0, {}
		function q:AddAsync(value, expiration) table.insert(list, { value = value, expires = os.clock() + (tonumber(expiration) or 0), hidden = 0 }) end
		function q:ReadAsync(wanted)
			local values, found = {}, {}
			for _, it in ipairs(list) do
				if #found < (wanted or 1) and it.expires > os.clock() and it.hidden <= os.clock() then
					it.hidden = os.clock() + 30; table.insert(found, it); table.insert(values, it.value)
				end
			end
			if #found == 0 then return {}, nil end
			count += 1; reads[tostring(count)] = found
			return values, tostring(count)
		end
		function q:RemoveAsync(id)
			for _, it in ipairs(reads[id] or {}) do local at = table.find(list, it); if at then table.remove(list, at) end end
			reads[id] = nil
		end
		queues[name] = q
		return q
	end
end
                                                                               
-- PathfindingService:CreatePath(agentParameters): ComputeAsync searches natively (pathfind: ground grid A* with the
-- agent's radius, height and jump), waypoints are PathWaypoints spaced by WaypointSpacing, Status is Success or NoPath.
-- Blocked fires (with the waypoint index) when CheckOcclusionAsync finds the path obstructed.
local PW = { __type = "PathWaypoint" }
PW.__index = function(w, k) if k == "position" then return rawget(w, "Position") end return nil end
PW.__tostring = function(w) return tostring(w.Position) .. ", " .. tostring(w.Action) end
PW.__eq = function(a, b) return a.Position == b.Position and a.Action == b.Action and a.Label == b.Label end
local function pathWaypoint(position, action, label)
	return setmetatable({ Position = position or GLOBALS.Vector3.zero, Action = action or Enum.PathWaypointAction.Walk, Label = label or "" }, PW)
end
GLOBALS.PathWaypoint = { new = pathWaypoint }
function M.CreatePath(_, params)
	params = type(params) == "table" and params or {}
	local radius = tonumber(params.AgentRadius) or 2
	local height = tonumber(params.AgentHeight) or 5
	local canJump = params.AgentCanJump ~= false
	local spacing = tonumber(params.WaypointSpacing) or 4
	if spacing == math.huge then spacing = 1e4 end
	local waypoints = {}
	local path
	path = {
		ClassName = "Path", Name = "Path", Status = Enum.PathStatus.NoPath,
		Blocked = newSignal(), Unblocked = newSignal(),
	}
	function path:ComputeAsync(from, to)
		if typeof(from) ~= "Vector3" then error("Unable to cast value to Vector3", 2) end
		if typeof(to) ~= "Vector3" then error("Unable to cast value to Vector3", 2) end
		table.clear(waypoints)
		local flat = N.pathfind(from.X, from.Y, from.Z, to.X, to.Y, to.Z, radius, height, canJump, spacing)
		if not flat then
			-- Roblox: a target off the navmesh or unreachable is NoPath; an empty path is ClosestNoPath-free here.
			path.Status = Enum.PathStatus.NoPath
			return
		end
		for i = 1, #flat, 4 do
			local action = flat[i + 3] == 1 and Enum.PathWaypointAction.Jump or Enum.PathWaypointAction.Walk
			table.insert(waypoints, pathWaypoint(GLOBALS.Vector3.new(flat[i], flat[i + 1], flat[i + 2]), action, ""))
		end
		path.Status = Enum.PathStatus.Success
	end
	function path:GetWaypoints() return table.clone(waypoints) end
	-- The first waypoint index (from start) whose segment to the next one is obstructed, or -1.
	function path:CheckOcclusionAsync(start)
		start = math.max(1, tonumber(start) or 1)
		for i = start, #waypoints - 1 do
			local a, b = waypoints[i].Position, waypoints[i + 1].Position
			local up = GLOBALS.Vector3.new(0, math.min(height * 0.5, 2.5), 0)
			local hit = GLOBALS.workspace:Raycast(a + up, (b + up) - (a + up))
			if hit and not (hit.Instance.CanCollide == false) then
				local model = hit.Instance:FindFirstAncestorOfClass("Model")
				if not (model and model:FindFirstChildOfClass("Humanoid")) then
					path.Blocked:Fire(i)
					return i
				end
			end
		end
		return -1
	end
	function path:Destroy() table.clear(waypoints) end
	function path:IsA(c) return c == "Path" or c == "Instance" end
	function path:GetPropertyChangedSignal() return newSignal() end
	return path
end
M.CreatePathAsync = M.CreatePath
-- Deprecated PathfindingService:ComputeRawPathAsync / ComputeSmoothPathAsync(start, finish, maxDistance).
function M.ComputeRawPathAsync(self, from, to) local p = M.CreatePath(self); p:ComputeAsync(from, to); return p end
M.ComputeSmoothPathAsync = M.ComputeRawPathAsync
function M.ReserveServer() local guid = M.GenerateGUID(nil, false); return guid, 0 end
function M.GetProductInfo(_, id)
	return { AssetId = id, ProductId = id, Name = "Unknown", Description = "", PriceInRobux = 0, IsForSale = false,
		Creator = { Id = 0, Name = "", CreatorType = "User" } }
end
function M.PlayerOwnsAsset() return false end
function M.GetPolicyInfoForPlayerAsync()
	return { ArePaidRandomItemsRestricted = false, AllowedExternalLinkReferences = {}, IsPaidItemTradingAllowed = false,
		IsSubjectToChinaPolicies = false, AreAdsAllowed = false }
end
function M.GetRankInGroup() return 0 end
function M.GetRoleInGroup() return "Guest" end
function M.IsInGroup() return false end
M.IsInGroupAsync = M.IsInGroup
M.GetRankInGroupAsync = M.GetRankInGroup
M.GetRoleInGroupAsync = M.GetRoleInGroup
function M.IsFriendsWith() return false end
function M.GetFriendsOnline() return {} end
function M.GetFriendsAsync() return { GetCurrentPage = function() return {} end, AdvanceToNextPageAsync = function() end, IsFinished = true } end
function M.GetJoinData() return { Members = {}, SourceGameId = 0, SourcePlaceId = 0 } end
function M.RequestStreamAroundAsync() end
function M.SetAccountAgeOverride() end
function M.AwardBadgeAsync(self, userId, badgeId) return M.AwardBadge(self, userId, badgeId) end
-- Deprecated services old games still call. PointsService:AwardPoints returns userId, pointsAwarded, the user's
-- balance in this game and in total (player points are gone, so nothing accrues); InsertService:ApproveAssetId did nothing.
function M.AwardPoints(_, userId, amount) return userId, 0, 0, 0 end
function M.GetGamePointBalance() return 0 end
function M.GetPointBalance() return 0 end
function M.GetAwardablePoints() return 0 end
function M.ApproveAssetId() end
-- Tool:Activate / Deactivate from a server script fire the tool's Activated / Deactivated, as on Roblox.
function M.Activate(self) if typeof(self) == "Instance" and self:IsA("Tool") then instSignal(idOf(self), "Activated"):Fire() end end
function M.Deactivate(self) if typeof(self) == "Instance" and self:IsA("Tool") then instSignal(idOf(self), "Deactivated"):Fire() end end
-- Player data persistence (Player:SaveNumber/LoadNumber and friends, deprecated but in 0.742): kept per user in a data
-- store of its own, loaded once per player and saved on every write.
do
	local cache = {}
	local function dataOf(player)
		local uid = tostring(player.UserId)
		if cache[uid] then return cache[uid] end
		local store = GLOBALS.game:GetService("DataStoreService"):GetDataStore("__RobloxDataPersistence")
		local ok, value = pcall(function() return store:GetAsync(uid) end)
		cache[uid] = { store = store, data = ok and type(value) == "table" and value or {} }
		return cache[uid]
	end
	local function save(player, key, value)
		local entry = dataOf(player)
		entry.data[tostring(key)] = value
		local uid = tostring(player.UserId)
		pcall(function() entry.store:SetAsync(uid, entry.data) end)
	end
	local function load(player, key, default, kind)
		local v = dataOf(player).data[tostring(key)]
		if type(v) ~= kind then return default end
		return v
	end
	function M.SaveNumber(self, key, value) save(self, key, tonumber(value) or 0) end
	function M.LoadNumber(self, key) return load(self, key, 0, "number") end
	function M.SaveString(self, key, value) save(self, key, tostring(value)) end
	function M.LoadString(self, key) return load(self, key, "", "string") end
	function M.SaveBoolean(self, key, value) save(self, key, value == true) end
	function M.LoadBoolean(self, key) return load(self, key, false, "boolean") end
	function M.SaveInstance() end
	function M.LoadInstance() return nil end
	function M.SaveList(self, key, value) save(self, key, type(value) == "table" and value or {}) end
	function M.LoadList(self, key) return load(self, key, {}, "table") end
	function M.WaitForDataReady(self) dataOf(self); return true end
	function M.IsDataReady() return true end
end
-- TestService (0.742): its output methods print to the server output like Roblox's ("TestService: ..."); Check and
-- Require pass or fail on a condition, Fail and Error report without stopping the script.
do
	local function where(source, line)
		if typeof(source) == "Instance" then return " (" .. source:GetFullName() .. (line and (", line " .. tostring(line)) or "") .. ")" end
		return ""
	end
	function M.Message(_, text, source, line) log(0, "TestService: " .. tostring(text) .. where(source, line)) end
	function M.Warn(_, condition, description, source, line)
		if not condition then log(1, "TestService: " .. tostring(description) .. where(source, line)) end
	end
	function M.Check(_, condition, description, source, line)
		if condition then log(0, "TestService.Check: passed " .. tostring(description) .. where(source, line))
		else log(2, "TestService.Check: failed " .. tostring(description) .. where(source, line)) end
	end
	M.Require = M.Check
	function M.Checkpoint(_, text, source, line) log(0, "TestService: Checkpoint " .. tostring(text) .. where(source, line)) end
	function M.Fail(_, description, source, line) log(2, "TestService: " .. tostring(description) .. where(source, line)) end
	M.Error = M.Fail
	function M.Done() log(0, "TestService: Done") end
end
-- InsertService:LoadAsset(id): a Model holding a fresh copy of the asset's top-level instances.
function M.LoadAsset(self, assetId)
	local id = tonumber(assetId) or 0
	if coroutine.isyieldable() then while not N.assetready(id) do sleep(0.05) end end
	local roots, why = N.loadasset(id)
	if not roots then error(tostring(why), 2) end
	local model = GLOBALS.Instance.new("Model")
	for _, rid in roots do wrap(rid).Parent = model end
	return model
end
M.LoadAssetVersion = function(self, versionId) error("LoadAssetVersion is not supported on this server", 2) end
function M.ApproveAssetVersionId() end
function M.BulkMoveTo(self, parts, cframes)
	for i, part in parts do if cframes[i] then part.CFrame = cframes[i] end end
end
function M.GetRealPhysicsFPS() return 60 end
function M.GetNumAwakeParts() return 0 end
function M.GetPhysicsThrottling() return 0 end

                                  
local NATIVE = { "TakeDamage", "BreakJoints", "MakeJoints", "GetMass", "Play", "Stop", "Pause", "Resume", "LoadCharacter",
	"Kick", "FindPartOnRay", "FindPartOnRayWithIgnoreList", "FindPartOnRayWithWhitelist", "Raycast", "MoveTo", "Move",
	"PivotTo", "GetPivot", "GetModelCFrame", "GetPrimaryPartCFrame", "GetExtentsSize", "GetModelSize", "GetBoundingBox", "TranslateBy",
	"SetNetworkOwner", "GetNetworkOwner", "SetNetworkOwnershipAuto", "CanSetNetworkOwnership", "ApplyImpulse",
	"ApplyAngularImpulse", "EquipTool", "UnequipTools", "ChangeState", "GetState", "SetStateEnabled", "GetTouchingParts",
	"GetConnectedParts", "GetRootPart", "Resize", "BreakJoints", "GetJoints", "IsGrounded", "GetVelocityAtPosition",
	"AddAccessory", "RemoveAccessories", "GetAccessories", "BuildRigFromAttachments", "GetPartsInPart",
	"GetPartBoundsInRadius", "GetPartBoundsInBox", "FindPartsInRegion3", "FindPartsInRegion3WithIgnoreList",
	"FindPartsInRegion3WithWhiteList", "DistanceFromCharacter", "GetLimb", "GetBodyPartR15", "ApplyDescription",
	"SetMinutesAfterMidnight", "GetMinutesAfterMidnight", "GetCharacterAppearanceAsync", "Emit", "Clear", "Lock", "Unlock" }
for _, name in NATIVE do
	M[name] = function(self, ...)
		local id = check(self, name)
		local out = encArgs({ id, name, n = 2 }, ...)
		local r = table.pack(N.call(table.unpack(out, 1, out.n)))
		if r[1] == "nomethod" then error(name .. " is not a valid member of " .. N.cls(id), 2) end
		return decAll(r, 2)
	end
end
-- Humanoid:GetStateEnabled: what SetStateEnabled last set (every state starts enabled).
do
	local disabled = setmetatable({}, { __mode = "k" })
	local nativeSet = M.SetStateEnabled
	function M.SetStateEnabled(self, state, enabled)
		local set = disabled[self] or {}
		disabled[self] = set
		set[typeof(state) == "EnumItem" and state.Value or tonumber(state) or -1] = enabled == false or nil
		return nativeSet(self, state, enabled)
	end
	function M.GetStateEnabled(self, state)
		local set = disabled[self]
		return not (set and set[typeof(state) == "EnumItem" and state.Value or tonumber(state) or -1])
	end
end

-- Terrain editing (ScriptRuntime.Terrain.cs): the 4-stud voxel grid, sent to every player after each edit.
do
	local VOXEL = { "Air", "Water", "Grass", "Slate", "Concrete", "Brick", "Sand", "WoodPlanks", "Rock", "Glacier", "Snow",
		"Sandstone", "Mud", "Basalt", "Ground", "CrackedLava", "Asphalt", "Cobblestone", "Ice", "LeafyGrass", "Salt", "Limestone", "Pavement" }
	local VOXEL_ID = {}
	for i, n in VOXEL do VOXEL_ID[n] = i - 1 end
	local function terrain(self, method)
		local id = check(self, method)
		if N.cls(id) ~= "Terrain" then error(method .. " is not a valid member of " .. N.cls(id), 3) end
		return id
	end
	local function matId(m, method)
		local name = typeof(m) == "EnumItem" and m.Name or (type(m) == "string" and m) or tostring(m):match("[^%.]+$")
		local id = VOXEL_ID[name]
		if not id then error(method .. ": " .. tostring(m) .. " is not a valid terrain material", 3) end
		return id
	end
	local function matEnum(id) return Enum.Material[VOXEL[id + 1] or "Air"] end
	-- position, then the rotation's right, up and back columns, then the extra values
	local function frame(c, ...)
		local x, y, z, r00, r01, r02, r10, r11, r12, r20, r21, r22 = c:GetComponents()
		local t = { x, y, z, r00, r10, r20, r01, r11, r21, r02, r12, r22, ... }
		return table.unpack(t, 1, 12 + select("#", ...))
	end
	local function edit(method, ok)
		if not ok then error(method .. ": the region is too large", 3) end
	end
	local function cells(region, res, method)
		if res ~= nil and tonumber(res) ~= 4 then error(method .. ": resolution must be 4", 3) end
		local lo = region.Min or (region.CFrame.Position - region.Size / 2)
		local hi = region.Max or (region.CFrame.Position + region.Size / 2)
		return math.floor(lo.X / 4 + 0.5), math.floor(lo.Y / 4 + 0.5), math.floor(lo.Z / 4 + 0.5),
			math.floor(hi.X / 4 + 0.5), math.floor(hi.Y / 4 + 0.5), math.floor(hi.Z / 4 + 0.5)
	end

	function M.FillBall(self, center, radius, material)
		terrain(self, "FillBall")
		edit("FillBall", N.terrain("ball", center.X, center.Y, center.Z, tonumber(radius) or 0, matId(material, "FillBall")))
	end
	function M.FillBlock(self, c, size, material)
		terrain(self, "FillBlock")
		edit("FillBlock", N.terrain("block", frame(c, size.X, size.Y, size.Z, matId(material, "FillBlock"))))
	end
	function M.FillCylinder(self, c, height, radius, material)
		terrain(self, "FillCylinder")
		edit("FillCylinder", N.terrain("cylinder", frame(c, tonumber(height) or 0, tonumber(radius) or 0, matId(material, "FillCylinder"))))
	end
	function M.FillWedge(self, c, size, material)
		terrain(self, "FillWedge")
		edit("FillWedge", N.terrain("wedge", frame(c, size.X, size.Y, size.Z, matId(material, "FillWedge"))))
	end
	function M.FillRegion(self, region, res, material)
		terrain(self, "FillRegion")
		local x0, y0, z0, x1, y1, z1 = cells(region, res, "FillRegion")
		edit("FillRegion", N.terrain("region", x0 * 4, y0 * 4, z0 * 4, x1 * 4, y1 * 4, z1 * 4, matId(material, "FillRegion")))
	end
	function M.ReplaceMaterial(self, region, res, from, to)
		terrain(self, "ReplaceMaterial")
		local x0, y0, z0, x1, y1, z1 = cells(region, res, "ReplaceMaterial")
		edit("ReplaceMaterial", N.terrain("replace", x0 * 4, y0 * 4, z0 * 4, x1 * 4, y1 * 4, z1 * 4,
			matId(from, "ReplaceMaterial"), matId(to, "ReplaceMaterial")))
	end
	local nativeClear = M.Clear
	function M.Clear(self, ...)
		local id = check(self, "Clear")
		if N.cls(id) ~= "Terrain" then return nativeClear(self, ...) end
		N.terrain("clear")
	end
	local function read(x0, y0, z0, x1, y1, z1, method)
		local flat = N.terrain("read", x0, y0, z0, x1, y1, z1)
		if not flat then error(method .. ": the region is too large", 3) end
		local nx, ny, nz = math.max(0, x1 - x0), math.max(0, y1 - y0), math.max(0, z1 - z0)
		local mats, occs = {}, {}
		for x = 1, nx do
			local mx, ox = {}, {}
			mats[x], occs[x] = mx, ox
			for y = 1, ny do mx[y], ox[y] = {}, {} end
		end
		local i = 1
		for z = 1, nz do
			for y = 1, ny do
				for x = 1, nx do
					mats[x][y][z] = matEnum(flat[i])
					occs[x][y][z] = flat[i + 1]
					i += 2
				end
			end
		end
		local size = Vector3.new(nx, ny, nz)
		mats.Size, occs.Size = size, size
		return mats, occs
	end
	function M.ReadVoxels(self, region, res)
		terrain(self, "ReadVoxels")
		local x0, y0, z0, x1, y1, z1 = cells(region, res, "ReadVoxels")
		return read(x0, y0, z0, x1, y1, z1, "ReadVoxels")
	end
	local function write(x0, y0, z0, mats, occs, method)
		local nx = #mats
		local ny = nx > 0 and #mats[1] or 0
		local nz = ny > 0 and #mats[1][1] or 0
		local parts = table.create(nx * ny * nz)
		local n = 0
		for z = 1, nz do
			for y = 1, ny do
				for x = 1, nx do
					local m = matId(mats[x][y][z], method)
					local o = occs and occs[x] and occs[x][y] and tonumber(occs[x][y][z]) or (m == 0 and 0 or 1)
					n += 1
					parts[n] = string.format("%02x%02x", m, math.clamp(math.floor(o * 255 + 0.5), 0, 255))
				end
			end
		end
		edit(method, N.terrain("write", x0, y0, z0, x0 + nx, y0 + ny, z0 + nz, table.concat(parts)))
	end
	function M.WriteVoxels(self, region, res, mats, occs)
		terrain(self, "WriteVoxels")
		local x0, y0, z0 = cells(region, res, "WriteVoxels")
		write(x0, y0, z0, mats, occs, "WriteVoxels")
	end
	-- Legacy cell API: whole cells by cell coordinates.
	function M.GetCell(self, x, y, z)
		terrain(self, "GetCell")
		local m = N.terrain("cell", x, y, z)
		return matEnum(m), Enum.CellBlock and Enum.CellBlock.Solid, Enum.CellOrientation and Enum.CellOrientation.NegZ
	end
	function M.SetCell(self, x, y, z, material)
		terrain(self, "SetCell")
		edit("SetCell", N.terrain("region", x * 4, y * 4, z * 4, x * 4 + 4, y * 4 + 4, z * 4 + 4, matId(material, "SetCell")))
	end
	function M.SetCells(self, region, material)
		terrain(self, "SetCells")
		local lo, hi = region.Min or region.min, region.Max or region.max
		edit("SetCells", N.terrain("region", lo.X * 4, lo.Y * 4, lo.Z * 4, hi.X * 4 + 4, hi.Y * 4 + 4, hi.Z * 4 + 4, matId(material, "SetCells")))
	end
	function M.CellCenterToWorld(self, x, y, z) terrain(self, "CellCenterToWorld") return Vector3.new(x * 4 + 2, y * 4 + 2, z * 4 + 2) end
	function M.CellCornerToWorld(self, x, y, z) terrain(self, "CellCornerToWorld") return Vector3.new(x * 4, y * 4, z * 4) end
	local function toCell(self, p)
		terrain(self, "WorldToCell")
		return Vector3.new(math.floor(p.X / 4), math.floor(p.Y / 4), math.floor(p.Z / 4))
	end
	M.WorldToCell, M.WorldToCellPreferSolid, M.WorldToCellPreferEmpty = toCell, toCell, toCell
	function M.ConvertToSmooth(self) terrain(self, "ConvertToSmooth") end
	function M.AutowedgeCell(self) terrain(self, "AutowedgeCell") return false end
	function M.AutowedgeCells(self) terrain(self, "AutowedgeCells") end
	-- MaterialColors: remembered per material (the client keeps the place's own colours).
	local colors = {}
	function M.GetMaterialColor(self, material)
		terrain(self, "GetMaterialColor")
		return colors[matId(material, "GetMaterialColor")] or Color3.new(0.5, 0.5, 0.5)
	end
	function M.SetMaterialColor(self, material, color)
		terrain(self, "SetMaterialColor")
		colors[matId(material, "SetMaterialColor")] = color
	end
	-- CopyRegion / PasteRegion through a TerrainRegion-like value holding the voxels.
	function M.CopyRegion(self, region)
		terrain(self, "CopyRegion")
		local lo, hi = region.Min or region.min, region.Max or region.max
		local mats, occs = read(lo.X, lo.Y, lo.Z, hi.X + 1, hi.Y + 1, hi.Z + 1, "CopyRegion")
		return { ClassName = "TerrainRegion", SizeInCells = mats.Size, _mats = mats, _occs = occs }
	end
	function M.PasteRegion(self, region, corner, pasteEmpty)
		terrain(self, "PasteRegion")
		if type(region) ~= "table" or not region._mats then error("PasteRegion: expected a TerrainRegion", 2) end
		write(corner.X, corner.Y, corner.Z, region._mats, region._occs, "PasteRegion")
	end
	function M.CountCells(self)
		terrain(self, "CountCells")
		return N.terrain("any") and 1 or 0
	end
end

-- InsertService / AssetService:CreateMeshPartAsync(meshId, ...): a MeshPart of that mesh at the mesh's own size.
function M.CreateMeshPartAsync(self, meshId, a, b)
	check(self, "CreateMeshPartAsync")
	local id = tonumber(meshId) or tonumber(tostring(meshId):match("(%d+)%s*$"))
	if not id then error("CreateMeshPartAsync: invalid mesh id " .. tostring(meshId), 2) end
	local x, y, z
	local waited = 0
	while true do
		x, y, z = N.meshsize(id)
		if x ~= false then break end
		if waited > 20 then break end
		sleep(0.1)
		waited += 0.1
	end
	if not x then error("CreateMeshPartAsync: failed to load mesh " .. tostring(meshId), 2) end
	local part = GLOBALS.Instance.new("MeshPart")
	part.MeshId = "rbxassetid://" .. id
	local size = Vector3.new(math.max(x, 0.001), math.max(y, 0.001), math.max(z, 0.001))
	pcall(function() part.InitialSize = size end)
	part.Size = size
	return part
end

-- TextService text measuring on the server: an estimate from the font size (average glyph about half the size wide),
-- wrapped to the frame's width like Roblox's.
do
	local function measure(text, size, width)
		text = tostring(text or "")
		size = tonumber(size) or 14
		width = tonumber(width) or math.huge
		if width <= 0 then width = math.huge end
		local glyph, maxW, lines = size * 0.5, 0, 0
		for line in (text .. "\n"):gmatch("([^\n]*)\n") do
			local lineW = 0
			for word in line:gmatch("%S+%s*") do
				local ww = utf8.len(word) or #word
				ww *= glyph
				if lineW > 0 and lineW + ww > width then
					maxW = math.max(maxW, lineW); lines += 1; lineW = 0
				end
				lineW += ww
			end
			maxW = math.max(maxW, math.min(lineW, width)); lines += 1
		end
		return Vector2.new(math.ceil(maxW), math.ceil(lines * size))
	end
	function M.GetTextSize(self, text, size, font, frame)
		check(self, "GetTextSize")
		return measure(text, size, frame and frame.X)
	end
	function M.GetTextBoundsAsync(self, params)
		check(self, "GetTextBoundsAsync")
		return measure(params.Text, params.Size, params.Width)
	end
	function M.GetTextSizeOffsetAsync(self, size) check(self, "GetTextSizeOffsetAsync") return 0 end
	-- ContentProvider:PreloadAsync: the server has nothing to download; it reports every content id as loaded.
	function M.PreloadAsync(self, items, callback)
		check(self, "PreloadAsync")
		if type(items) ~= "table" then error("PreloadAsync: expected an array", 2) end
		for _, item in items do
			if callback then
				local content = type(item) == "string" and item or (typeof(item) == "Instance" and (item:IsA("Sound") and item.SoundId
					or item:IsA("Decal") and item.Texture or item:IsA("Animation") and item.AnimationId or "")) or ""
				task.spawn(callback, content, Enum.AssetFetchStatus.Success)
			end
		end
	end
	function M.IsUserFeatureEnabled(self) check(self, "IsUserFeatureEnabled") return false end
end
                                                                        
-- Web requests (ScriptRuntime.Http.cs). The calling script yields until the answer is in, like Roblox's *Async calls.
local function httpRequest(api, method, url, headers, body, level)
	local started, id = pcall(N.httpstart, api, method, url, headers and M.JSONEncode(nil, headers) or nil, body)
	if not started then error(tostring(id), level + 1) end
	while true do
		local ok, status, message, text, headerJson, err = N.httppoll(id)
		if status ~= nil then return ok, status, message, text, headerJson, err end
		sleep(0.03)
	end
end
local function siteJson(method, path, body)
	local ok, status, message, text = httpRequest(true, method, path, nil, body and M.JSONEncode(nil, body) or nil, 2)
	if not ok then return nil, status and status > 0 and ("HTTP " .. status .. " (" .. tostring(message) .. ")") or "HTTP 0" end
	local decoded, value = pcall(M.JSONDecode, nil, text)
	if not decoded then return nil, "Can't parse JSON" end
	return value
end

-- Groups: this site's groups (GroupsController), like Roblox's GroupService and Player group methods. A group id the site
-- doesn't have (an admin script's Roblox group) is looked up on Roblox for its public info; no player is its member.
do
	local function pages(items)
		local finished = true
		return { IsFinished = finished, GetCurrentPage = function() return items end, AdvanceToNextPageAsync = function() end }
	end
	local userGroupsCache = {}
	local function userGroups(userId, fresh, level)
		userId = tonumber(userId)
		if not userId or userId <= 0 then return {} end
		local cached = userGroupsCache[userId]
		if cached and (not fresh or os.clock() - cached.at < 10) then return cached.list end
		local data, err = siteJson("GET", "/_h/groups/v1/users/" .. math.floor(userId) .. "/groups/roles")
		if not data then
			if cached then return cached.list end
			error("GroupService: " .. tostring(err), level + 1)
		end
		local list = {}
		for _, row in data.data or {} do
			list[#list + 1] = { Id = row.group.id, Name = row.group.name, Description = row.group.description or "",
				EmblemUrl = "", Rank = row.role.rank, Role = row.role.name, IsPrimary = row.isPrimaryGroup == true, IsInClan = false }
		end
		userGroupsCache[userId] = { at = os.clock(), list = list }
		return list
	end
	local function membership(player, groupId, fresh, method)
		if typeof(player) ~= "Instance" or not player:IsA("Player") then error(method .. ": expected a Player", 3) end
		groupId = tonumber(groupId)
		if not groupId then error(method .. ": Argument 1 missing or nil", 3) end
		for _, g in userGroups(player.UserId, fresh, 2) do
			if g.Id == groupId then return g end
		end
		return nil
	end
	function M.IsInGroup(self, groupId) return membership(self, groupId, false, "IsInGroup") ~= nil end
	function M.GetRankInGroup(self, groupId) local g = membership(self, groupId, false, "GetRankInGroup") return g and g.Rank or 0 end
	function M.GetRoleInGroup(self, groupId) local g = membership(self, groupId, false, "GetRoleInGroup") return g and g.Role or "Guest" end
	function M.IsInGroupAsync(self, groupId) return membership(self, groupId, true, "IsInGroupAsync") ~= nil end
	function M.GetRankInGroupAsync(self, groupId) local g = membership(self, groupId, true, "GetRankInGroupAsync") return g and g.Rank or 0 end
	function M.GetRoleInGroupAsync(self, groupId) local g = membership(self, groupId, true, "GetRoleInGroupAsync") return g and g.Role or "Guest" end

	local infoCache = {}
	local function groupInfo(groupId, level)
		groupId = tonumber(groupId)
		if not groupId or groupId <= 0 or groupId ~= math.floor(groupId) then error("Argument 1 missing or nil", level + 1) end
		if infoCache[groupId] then return infoCache[groupId] end
		local g = siteJson("GET", "/_h/groups/v1/groups/" .. groupId)
		local roles = g and siteJson("GET", "/_h/groups/v1/groups/" .. groupId .. "/roles")
		if not g then
			g = siteJson("GET", "roblox-group:" .. groupId)
			roles = g and siteJson("GET", "roblox-group:" .. groupId .. "/roles")
		end
		if not g or not g.name then error("HTTP 400 (Bad Request)", level + 1) end
		local info = { Id = groupId, Name = g.name, Description = g.description or "", EmblemUrl = "",
			Owner = g.owner and { Id = g.owner.userId or g.owner.id, Name = g.owner.username or g.owner.name } or nil, Roles = {} }
		for _, r in (roles and roles.roles) or {} do
			info.Roles[#info.Roles + 1] = { Name = r.name, Rank = r.rank, MemberCount = r.memberCount or 0 }
		end
		infoCache[groupId] = info
		return info
	end
	function M.GetGroupInfoAsync(self, groupId) check(self, "GetGroupInfoAsync") return table.clone(groupInfo(groupId, 2)) end
	function M.GetGroupsAsync(self, userId)
		check(self, "GetGroupsAsync")
		return table.clone(userGroups(userId, true, 2))
	end
	function M.GetAlliesAsync(self, groupId) check(self, "GetAlliesAsync") groupInfo(groupId, 2) return pages({}) end
	function M.GetEnemiesAsync(self, groupId) check(self, "GetEnemiesAsync") groupInfo(groupId, 2) return pages({}) end
end

-- TeleportService: the 0.742 API. TeleportInProgress (0.742's hidden signal) goes to the client, but the actual
-- hand-off to another server is not implemented yet (see send).
do
	local settings = {}
	local function players(list, method)
		if typeof(list) == "Instance" then list = { list } end
		if type(list) ~= "table" or #list == 0 then error(method .. ": players must be a non-empty array of Players", 3) end
		for _, p in list do
			if typeof(p) ~= "Instance" or not p:IsA("Player") then error(method .. ": players must be Players", 3) end
		end
		return list
	end
	-- Server-to-server teleports aren't carried out yet: like a teleport Roblox can't complete, each player's
	-- TeleportInitFailed fires (so games retry or tell the player) and they stay in this server.
	local function send(placeId, list, info)
		placeId = tonumber(placeId)
		local ts = GLOBALS.game:GetService("TeleportService")
		for _, p in list do
			local t = table.clone(info)
			t.placeId = placeId
			N.log(0, ("TeleportService: %s to place %d%s (not available)"):format(p.Name, placeId, t.instanceId and (" job " .. t.instanceId) or ""))
			N.teleportevent("progress", idOf(p), t)
			task.delay(1, function()
				instSignal(idOf(ts), "TeleportInitFailed"):Fire(p, Enum.TeleportResult.Failure,
					"Teleporting between places isn't available on this server yet.", placeId, nil)
			end)
		end
	end
	function M.Teleport(self, placeId, player, teleportData, loadingGui)
		check(self, "Teleport")
		if not tonumber(placeId) then error("Teleport: placeId must be a number", 2) end
		if player == nil then error("Teleport: a player is required on the server", 2) end
		send(placeId, players(player, "Teleport"), { teleportData = teleportData })
	end
	function M.TeleportToPlaceInstance(self, placeId, instanceId, player, spawnName, teleportData)
		check(self, "TeleportToPlaceInstance")
		send(placeId, players(player, "TeleportToPlaceInstance"), { instanceId = tostring(instanceId), spawnName = spawnName, teleportData = teleportData })
	end
	function M.TeleportToSpawnByName(self, placeId, spawnName, player, teleportData)
		check(self, "TeleportToSpawnByName")
		send(placeId, players(player, "TeleportToSpawnByName"), { spawnName = tostring(spawnName), teleportData = teleportData })
	end
	function M.TeleportToPrivateServer(self, placeId, code, list, spawnName, teleportData)
		check(self, "TeleportToPrivateServer")
		send(placeId, players(list, "TeleportToPrivateServer"), { reservedServerAccessCode = tostring(code), spawnName = spawnName, teleportData = teleportData })
	end
	function M.TeleportPartyAsync(self, placeId, list, teleportData)
		check(self, "TeleportPartyAsync")
		send(placeId, players(list, "TeleportPartyAsync"), { teleportData = teleportData })
		return tostring(math.random(1e9))
	end
	local reserved = 0
	function M.ReserveServer(self, placeId)
		check(self, "ReserveServer")
		reserved += 1
		local code = ("%08x-%04x-%04x-%04x-%012x"):format(math.random(0, 0x7fffffff), reserved, tonumber(placeId) % 0x10000, math.random(0, 0xffff), os.time())
		return code, code
	end
	M.ReserveServerAsync = M.ReserveServer
	function M.TeleportAsync(self, placeId, list, options)
		check(self, "TeleportAsync")
		local info = {}
		if options then
			info.teleportData = options._data
			if options.ServerInstanceId and options.ServerInstanceId ~= "" then info.instanceId = options.ServerInstanceId end
			if options.ReservedServerAccessCode and options.ReservedServerAccessCode ~= "" then info.reservedServerAccessCode = options.ReservedServerAccessCode end
			if options.ShouldReserveServer then info.reservedServerAccessCode = (M.ReserveServer(self, placeId)) end
		end
		send(placeId, players(list, "TeleportAsync"), info)
		return { PrivateServerId = info.reservedServerAccessCode or "", ReservedServerAccessCode = info.reservedServerAccessCode or "" }
	end
	function M.GetPlayerPlaceInstanceAsync(self, userId)
		check(self, "GetPlayerPlaceInstanceAsync")
		for _, p in GLOBALS.game:GetService("Players"):GetPlayers() do
			if p.UserId == tonumber(userId) then return true, "", GLOBALS.game.PlaceId, GLOBALS.game.JobId end
		end
		error("GetPlayerPlaceInstanceAsync: the user is not in a game", 2)
	end
	function M.SetTeleportSetting(self, key, value) check(self, "SetTeleportSetting") settings[tostring(key)] = value end
	function M.GetTeleportSetting(self, key) check(self, "GetTeleportSetting") return settings[tostring(key)] end
	function M.GetLocalPlayerTeleportData() return nil end
	function M.SetTeleportGui() end
	function M.GetArrivingTeleportGui() return nil end
	-- TeleportOptions (an Instance on Roblox): ServerInstanceId, ReservedServerAccessCode, ShouldReserveServer, teleport data.
	GLOBALS.__TeleportOptions = function()
		local o = { ServerInstanceId = "", ReservedServerAccessCode = "", ShouldReserveServer = false, ClassName = "TeleportOptions" }
		function o:SetTeleportData(data) self._data = data end
		function o:GetTeleportData() return self._data end
		return o
	end
end

-- HttpService (0.742): GetAsync, PostAsync and RequestAsync reach the internet (never Roblox's or this site's own hosts,
-- nor internal addresses). Like Roblox, a non-2xx answer is an error for Get/PostAsync and a result for RequestAsync.
local function isHttpService(self) return typeof(self) == "Instance" and self.ClassName == "HttpService" end
local CONTENT_TYPES = { [0] = "application/json", "application/x-www-form-urlencoded", "application/xml", "text/plain", "text/xml" }
local function contentTypeOf(v)
	if v == nil then return "application/json" end
	if typeof(v) == "EnumItem" then return CONTENT_TYPES[v.Value] or "application/json" end
	return CONTENT_TYPES[tonumber(v) or 0] or "application/json"
end
local function httpResult(ok, status, message, text, err, level)
	if err then error(err, level + 1) end
	if not ok then error(("HTTP %d (%s)"):format(status, tostring(message)), level + 1) end
	return text
end
function M.GetAsync(self, url, nocache, headers)
	if not isHttpService(self) then error("GetAsync is not a valid member of " .. N.cls(check(self, "GetAsync")), 2) end
	local ok, status, message, text, _, err = httpRequest(false, "GET", tostring(url), type(headers) == "table" and headers or nil, nil, 2)
	return httpResult(ok, status, message, text, err, 2)
end
function M.PostAsync(self, url, data, contentType, compress, headers)
	if not isHttpService(self) then error("PostAsync is not a valid member of " .. N.cls(check(self, "PostAsync")), 2) end
	local h = type(headers) == "table" and table.clone(headers) or {}
	h["Content-Type"] = contentTypeOf(contentType)
	local ok, status, message, text, _, err = httpRequest(false, "POST", tostring(url), h, tostring(data or ""), 2)
	return httpResult(ok, status, message, text, err, 2)
end
function M.RequestAsync(self, options)
	if not isHttpService(self) then error("RequestAsync is not a valid member of " .. N.cls(check(self, "RequestAsync")), 2) end
	if type(options) ~= "table" or type(options.Url) ~= "string" then error("Url field is required", 2) end
	local ok, status, message, text, headerJson, err = httpRequest(false, tostring(options.Method or "GET"), options.Url,
		type(options.Headers) == "table" and options.Headers or nil, options.Body ~= nil and tostring(options.Body) or nil, 2)
	if err then error(err, 2) end
	return { Success = ok, StatusCode = status, StatusMessage = message, Headers = M.JSONDecode(nil, headerJson), Body = text }
end
function M.GetSecret(_, key) error(("Can't find secret with given key %q"):format(tostring(key)), 2) end

-- MarketplaceService and GamePassService: game passes and developer products are the site's own (GamePurchases.cs).
do
	local ownedPass = {}
	function M.UserOwnsGamePassAsync(_, userId, passId)
		userId, passId = tonumber(userId), tonumber(passId)
		if not userId or not passId then error("Unable to cast to int64", 2) end
		local key = userId .. ":" .. passId
		if ownedPass[key] then return true end
		local answer, why = siteJson("POST", "/_h/gamejoin/v1/game-passes/owned", { userId = userId, gamePassIds = { passId } })
		-- The site not answering is not the game's fault: the pass reads as not owned (and is asked again next time).
		if not answer then log(2, "UserOwnsGamePassAsync: " .. tostring(why)); return false end
		for _, id in ipairs(answer.owned or {}) do if tonumber(id) == passId then ownedPass[key] = true; return true end end
		return false
	end
	-- GamePassService:PlayerHasPass(player, gamePassId) (deprecated, still used by old games).
	function M.PlayerHasPass(self, player, passId)
		if typeof(player) ~= "Instance" then error("Argument 1 missing or nil", 2) end
		return M.UserOwnsGamePassAsync(self, player.UserId, passId)
	end
	local infoCache = {}
	function M.GetProductInfo(_, id, infoType)
		id = tonumber(id)
		if not id then error("Argument 1 missing or nil", 2) end
		local kind = infoType == nil and 0 or (typeof(infoType) == "EnumItem" and infoType.Value or tonumber(infoType) or 0)
		local key = kind .. ":" .. id
		if infoCache[key] then return table.clone(infoCache[key]) end
		local path = kind == 2 and ("/_h/apis/game-passes/v1/game-passes/" .. id .. "/product-info")
			or kind == 1 and ("/_h/apis/developer-products/v1/developer-products/" .. id .. "/details")
			or ("/_h/economy/v2/assets/" .. id .. "/details")
		local info, why = siteJson("GET", path)
		if not info then error("MarketplaceService:GetProductInfo() failed because " .. tostring(why), 2) end
		infoCache[key] = info
		return table.clone(info)
	end
	M.GetProductInfoAsync = M.GetProductInfo
	function M.PlayerOwnsAsset(_, player, assetId)
		if typeof(player) ~= "Instance" then error("Argument 1 missing or nil", 2) end
		local answer = siteJson("GET", ("/_h/inventory/v1/users/%d/items/0/%d/is-owned"):format(player.UserId, tonumber(assetId) or 0))
		return answer == true
	end
	M.PlayerOwnsAssetAsync = M.PlayerOwnsAsset
	function M.UserOwnsAssetAsync(self, userId, assetId)
		local answer = siteJson("GET", ("/_h/inventory/v1/users/%d/items/0/%d/is-owned"):format(tonumber(userId) or 0, tonumber(assetId) or 0))
		return answer == true
	end

	-- Prompts open the player's own purchase prompt (the client's CoreGui buys through the site and reports back).
	local function prompt(event, player, id, equip, level)
		if typeof(player) ~= "Instance" or not player:IsA("Player") then error("Argument 1 missing or nil", level + 1) end
		id = tonumber(id)
		if not id and event ~= "PromptPremiumPurchaseRequested" then error("Argument 2 missing or nil", level + 1) end
		N.prompt(event, idOf(player), id or 0, equip == true)
	end
	function M.PromptGamePassPurchase(_, player, id) prompt("PromptGamePassPurchaseRequested", player, id, false, 2) end
	function M.PromptProductPurchase(_, player, id, equip) prompt("PromptProductPurchaseRequested", player, id, equip, 2) end
	function M.PromptPurchase(_, player, id, equip) prompt("PromptPurchaseRequested", player, id, equip, 2) end
	function M.PromptBundlePurchase(_, player, id) prompt("PromptBundlePurchaseRequested", player, id, false, 2) end
	function M.PromptPremiumPurchase(_, player) prompt("PromptPremiumPurchaseRequested", player, 0, false, 2) end
	function M.PromptSubscriptionPurchase() end
	function M.GetRobuxBalance() return 0 end
	function M.GetDeveloperProductsAsync()
		return { GetCurrentPage = function() return {} end, AdvanceToNextPageAsync = function() end, IsFinished = true }
	end

	-- ProcessReceipt: receipts of players in this server, handed to the game's callback until it answers PurchaseGranted
	-- (then completed on the site), like Roblox. Checked every few seconds, and right away when a prompt finishes.
	local running, wake = false, false
	local inFlight = {}
	local function checkReceipts()
		local mps = GLOBALS.game:GetService("MarketplaceService")
		local handler = callbacks[idOf(mps)]
		if type(handler) ~= "function" then return end
		local ids = {}
		for _, p in M.GetPlayers(GLOBALS.game:GetService("Players")) do table.insert(ids, p.UserId) end
		if #ids == 0 then return end
		local answer = siteJson("POST", "/_h/gamejoin/v1/receipts/pending", { userIds = ids })
		for _, r in ipairs(answer and answer.receipts or {}) do
			if not inFlight[r.id] then
				inFlight[r.id] = true
				task.spawn(function()
					local info = { PlayerId = r.userId, PlaceIdWherePurchased = r.placeId, PurchaseId = r.id, ProductId = r.productId,
						CurrencyType = Enum.CurrencyType.Robux, CurrencySpent = r.price, ProductPurchaseChannel = Enum.ProductPurchaseChannel.InExperience }
					local ok, decision = pcall(handler, info)
					if not ok then log(2, "ProcessReceipt: " .. tostring(decision)) end
					if ok and decision == Enum.ProductPurchaseDecision.PurchaseGranted then
						siteJson("POST", "/_h/gamejoin/v1/receipts/complete", { receiptId = r.id })
					end
					inFlight[r.id] = nil
				end)
			end
		end
	end
	startReceipts = function()
		if running then return end
		running = true
		local mps = GLOBALS.game:GetService("MarketplaceService")
		mps.PromptProductPurchaseFinished:Connect(function(_, _, purchased) if purchased then wake = true end end)
		mps.ClientPurchaseSuccess:Connect(function() wake = true end)
		task.spawn(function()
			local waited = 0
			while true do
				sleep(0.25)
				waited += 0.25
				if wake or waited >= 6 then
					wake, waited = false, 0
					local ok, err = pcall(checkReceipts)
					if not ok then log(2, "ProcessReceipt check: " .. tostring(err)) end
				end
			end
		end)
	end
end
                                                         
function M.GetMinutesAfterMidnight(self) return self.ClockTime * 60 end
function M.SetMinutesAfterMidnight(self, minutes) self.ClockTime = (minutes % 1440) / 60 end

-- Avatars as HumanoidDescriptions (0.742): Players:GetHumanoidDescriptionFromUserId, GetCharacterAppearanceInfoAsync,
-- CreateHumanoidModelFromDescription/UserId, Humanoid:ApplyDescription/GetAppliedDescription and HumanoidDescription's
-- accessory and emote methods. Models are built natively (the R15 rig dressed like a joining player's).
do
	local RIGID = { [8] = "HatAccessory", [41] = "HairAccessory", [42] = "FaceAccessory", [43] = "NeckAccessory",
		[44] = "ShouldersAccessory", [45] = "FrontAccessory", [46] = "BackAccessory", [47] = "WaistAccessory" }
	local LAYERED = { [64] = "TShirt", [65] = "Shirt", [66] = "Pants", [67] = "Jacket", [68] = "Sweater", [69] = "Shorts",
		[70] = "LeftShoe", [71] = "RightShoe", [72] = "DressSkirt" }
	local SINGLE = { [17] = "Head", [79] = "Head", [27] = "Torso", [28] = "RightArm", [29] = "LeftArm", [30] = "LeftLeg",
		[31] = "RightLeg", [2] = "GraphicTShirt", [11] = "Shirt", [12] = "Pants", [18] = "Face", [48] = "ClimbAnimation",
		[50] = "FallAnimation", [51] = "IdleAnimation", [52] = "JumpAnimation", [53] = "RunAnimation", [54] = "SwimAnimation",
		[55] = "WalkAnimation", [78] = "MoodAnimation" }
	local TYPE_OF = {}
	for t, p in SINGLE do if TYPE_OF[p] == nil then TYPE_OF[p] = t end end
	TYPE_OF.Head = 17
	local LAYERED_TYPE = {}
	for t, name in LAYERED do LAYERED_TYPE[name] = t end
	local COLORS = { HeadColor = "Head", TorsoColor = "Torso", LeftArmColor = "Left Arm", RightArmColor = "Right Arm",
		LeftLegColor = "Left Leg", RightLegColor = "Right Leg" }
	local COLOR_IDS = { HeadColor = "headColorId", TorsoColor = "torsoColorId", LeftArmColor = "leftArmColorId",
		RightArmColor = "rightArmColorId", LeftLegColor = "leftLegColorId", RightLegColor = "rightLegColorId" }
	local SCALES = { WidthScale = "width", HeightScale = "height", DepthScale = "depth", HeadScale = "head",
		BodyTypeScale = "bodyType", ProportionScale = "proportion" }
	local SCALE_VALUES = { WidthScale = "BodyWidthScale", HeightScale = "BodyHeightScale", DepthScale = "BodyDepthScale",
		HeadScale = "HeadScale", BodyTypeScale = "BodyTypeScale", ProportionScale = "BodyProportionScale" }
	local SCALE_DEFAULTS = { WidthScale = 1, HeightScale = 1, DepthScale = 1, HeadScale = 1, BodyTypeScale = 0, ProportionScale = 0 }

	local function get(desc, key, default)
		local ok, v = pcall(function() return desc[key] end)
		if ok and v ~= nil then return v end
		return default
	end
	local function ids(list)
		local out = {}
		for piece in string.gmatch(tostring(list or ""), "[^,%s]+") do
			local n = tonumber(piece)
			if n and n > 0 then table.insert(out, n) end
		end
		return out
	end
	local function blob(desc)
		local text = get(desc, "AccessoryBlob", "")
		if text == "" then return {} end
		local ok, list = pcall(M.JSONDecode, nil, text)
		return ok and type(list) == "table" and list or {}
	end
	local function setBlob(desc, list) desc.AccessoryBlob = M.JSONEncode(nil, list) end

	local function yieldFor(native, arg)
		while true do
			local r, why = native(arg)
			if r ~= false then return r, why end
			sleep(0.05)
		end
	end

	-- avatar/v1/users/{id}/avatar, as Roblox's GetCharacterAppearanceInfoAsync returns it.
	local function avatarOf(userId, level)
		local id = tonumber(userId)
		if not id then error("Argument 1 missing or nil", level + 1) end
		local json, why = yieldFor(N.avatar, id)
		if not json then error(tostring(why), level + 1) end
		return M.JSONDecode(nil, json)
	end
	function M.GetCharacterAppearanceInfoAsync(_, userId) return avatarOf(userId, 2) end

	local function describe(info)
		local desc = GLOBALS.Instance.new("HumanoidDescription")
		local colors = info.bodyColors or {}
		for prop, key in COLOR_IDS do
			local n = tonumber(colors[key])
			if n then desc[prop] = BrickColor.new(n).Color end
		end
		local scales = info.scales or {}
		for prop, key in SCALES do
			local v = tonumber(scales[key])
			if v then desc[prop] = v end
		end
		local rigid, layered = {}, {}
		for _, asset in info.assets or {} do
			local id, t = tonumber(asset.id), asset.assetType and tonumber(asset.assetType.id)
			if id and t then
				if RIGID[t] then
					rigid[RIGID[t]] = rigid[RIGID[t]] or {}
					table.insert(rigid[RIGID[t]], tostring(id))
				elseif LAYERED[t] then
					local order = asset.meta and tonumber(asset.meta.order) or #layered + 1
					table.insert(layered, { AssetId = id, AccessoryType = LAYERED[t], Order = order, IsLayered = true,
						Puffiness = asset.meta and tonumber(asset.meta.puffiness) or nil })
				elseif SINGLE[t] then
					desc[SINGLE[t]] = id
				end
			end
		end
		for prop, list in rigid do desc[prop] = table.concat(list, ",") end
		if #layered > 0 then setBlob(desc, layered) end
		local emotes, equipped = {}, {}
		for _, e in info.emotes or {} do
			local name = tostring(e.assetName or ("Emote " .. tostring(e.assetId)))
			emotes[name] = emotes[name] or {}
			table.insert(emotes[name], tonumber(e.assetId))
			table.insert(equipped, { Slot = tonumber(e.position), Name = name })
		end
		desc:SetEmotes(emotes)
		desc:SetEquippedEmotes(equipped)
		return desc
	end
	function M.GetHumanoidDescriptionFromUserId(_, userId) return describe(avatarOf(userId, 2)) end

	-- The spec humanoidmodel() builds from: body colours as 0-255, scales, and every asset to wear with its type.
	local function specOf(desc, r15)
		local colors, scales, assets = {}, {}, {}
		for prop, slot in COLORS do
			local c = get(desc, prop, nil)
			if typeof(c) == "Color3" then colors[slot] = { math.floor(c.R * 255 + 0.5), math.floor(c.G * 255 + 0.5), math.floor(c.B * 255 + 0.5) } end
		end
		for prop, key in SCALES do scales[key] = tonumber(get(desc, prop, SCALE_DEFAULTS[prop])) or SCALE_DEFAULTS[prop] end
		for prop, t in TYPE_OF do
			local id = tonumber(get(desc, prop, 0)) or 0
			if id > 0 then table.insert(assets, { id, t }) end
		end
		for t, prop in RIGID do
			for _, id in ids(get(desc, prop, "")) do table.insert(assets, { id, t }) end
		end
		for _, entry in blob(desc) do
			local id, t = tonumber(entry.AssetId), LAYERED_TYPE[tostring(entry.AccessoryType)]
			if id and t then table.insert(assets, { id, t }) end
		end
		return M.JSONEncode(nil, { r15 = r15, colors = colors, scales = scales, assets = assets })
	end
	local function isR15(rigType)
		if rigType == nil then return true end
		if typeof(rigType) == "EnumItem" then return rigType.Name == "R15" end
		return rigType == 1 or rigType == "R15"
	end
	local function buildModel(desc, r15, level)
		if typeof(desc) ~= "Instance" or not desc:IsA("HumanoidDescription") then error("Argument 1 missing or nil", level + 1) end
		local id, why = yieldFor(N.humanoidmodel, specOf(desc, r15))
		if not id then error(tostring(why), level + 1) end
		local model = wrap(id)
		local humanoid = model:FindFirstChildOfClass("Humanoid")
		if humanoid then
			local applied = desc:Clone()
			applied.Name = "HumanoidDescription"
			applied.Parent = humanoid
		end
		return model
	end
	function M.CreateHumanoidModelFromDescription(_, desc, rigType) return buildModel(desc, isR15(rigType), 2) end
	function M.CreateHumanoidModelFromUserId(_, userId)
		local info = avatarOf(userId, 2)
		return buildModel(describe(info), info.playerAvatarType ~= "R6", 2)
	end
	M.CreateHumanoidModelFromDescriptionAsync = M.CreateHumanoidModelFromDescription
	M.CreateHumanoidModelFromUserIdAsync = M.CreateHumanoidModelFromUserId
	M.GetHumanoidDescriptionFromUserIdAsync = M.GetHumanoidDescriptionFromUserId

	-- HumanoidDescription methods.
	local nativeGetAccessories = M.GetAccessories
	function M.GetAccessories(self, includeRigid)
		if not self:IsA("HumanoidDescription") then return nativeGetAccessories(self, includeRigid) end
		local out = {}
		for _, entry in blob(self) do
			table.insert(out, { AssetId = tonumber(entry.AssetId), AccessoryType = Enum.AccessoryType[entry.AccessoryType],
				IsLayered = entry.IsLayered ~= false, Order = entry.Order, Puffiness = entry.Puffiness })
		end
		if includeRigid then
			for t, prop in RIGID do
				local kind = string.gsub(prop, "Accessory$", "")
				if kind == "Shoulders" then kind = "Shoulder" end
				for _, id in ids(get(self, prop, "")) do
					table.insert(out, { AssetId = id, AccessoryType = Enum.AccessoryType[kind], IsLayered = false })
				end
			end
		end
		return out
	end
	function M.SetAccessories(self, list, includeRigid)
		local layered, rigid = {}, {}
		for _, entry in list or {} do
			local kind = typeof(entry.AccessoryType) == "EnumItem" and entry.AccessoryType.Name or tostring(entry.AccessoryType)
			if entry.IsLayered then
				table.insert(layered, { AssetId = tonumber(entry.AssetId), AccessoryType = kind, Order = entry.Order,
					IsLayered = true, Puffiness = entry.Puffiness })
			elseif includeRigid then
				local prop = (kind == "Shoulder" and "Shoulders" or kind) .. "Accessory"
				rigid[prop] = rigid[prop] or {}
				table.insert(rigid[prop], tostring(entry.AssetId))
			end
		end
		setBlob(self, layered)
		if includeRigid then
			for _, prop in RIGID do self[prop] = table.concat(rigid[prop] or {}, ",") end
		end
	end
	function M.GetEmotes(self)
		local out = {}
		for name, rest in string.gmatch(get(self, "EmotesDataInternal", ""), "([^%^\\]+)%^([^\\]*)\\") do
			local list = {}
			for id in string.gmatch(rest, "(%d+)") do table.insert(list, tonumber(id)) end
			out[name] = list
		end
		return out
	end
	function M.SetEmotes(self, emotes)
		local parts = {}
		for name, list in emotes or {} do
			local text = string.gsub(string.gsub(tostring(name), "%^", ""), "\\", "")
			for _, id in (type(list) == "table" and list or { list }) do text ..= "^" .. tostring(math.floor(tonumber(id) or 0)) end
			table.insert(parts, text .. "^\\")
		end
		table.sort(parts)
		self.EmotesDataInternal = table.concat(parts)
	end
	function M.AddEmote(self, name, assetId)
		local emotes = M.GetEmotes(self)
		local list = emotes[name] or {}
		for _, id in list do if id == assetId then error("Emote already exists with that name and asset id", 2) end end
		table.insert(list, assetId)
		emotes[name] = list
		M.SetEmotes(self, emotes)
	end
	function M.RemoveEmote(self, name)
		local emotes = M.GetEmotes(self)
		emotes[name] = nil
		M.SetEmotes(self, emotes)
	end
	function M.GetEquippedEmotes(self)
		local out = {}
		for slot, name in string.gmatch(get(self, "EquippedEmotesDataInternal", ""), "(%d+)%^([^\\]*)\\") do
			table.insert(out, { Slot = tonumber(slot), Name = name })
		end
		table.sort(out, function(a, b) return a.Slot < b.Slot end)
		return out
	end
	function M.SetEquippedEmotes(self, list)
		local parts = {}
		for i, entry in list or {} do
			local slot, name = i, entry
			if type(entry) == "table" then slot, name = tonumber(entry.Slot) or i, entry.Name end
			if slot >= 1 and slot <= 8 and name then table.insert(parts, slot .. "^" .. tostring(name) .. "\\") end
		end
		self.EquippedEmotesDataInternal = table.concat(parts)
	end

	-- Humanoid:ApplyDescription: builds the described character for this rig type, then gives the existing character its
	-- body (meshes, sizes, colours, attachments and joints), clothing, face, scale values, accessories and animations.
	local function copyAnimations(character, desc)
		local animate = character:FindFirstChild("Animate")
		if not animate then return end
		for prop in { ClimbAnimation = 1, FallAnimation = 1, IdleAnimation = 1, JumpAnimation = 1, RunAnimation = 1,
			SwimAnimation = 1, WalkAnimation = 1, MoodAnimation = 1 } do
			local id = tonumber(get(desc, prop, 0)) or 0
			if id > 0 then
				local ok, model = pcall(M.LoadAsset, nil, id)
				if ok and model then
					for _, folder in model:GetDescendants() do
						if folder:IsA("StringValue") and folder.Parent and folder.Parent.Name == "R15Anim" then
							local target = animate:FindFirstChild(folder.Name)
							if target then
								for _, old in target:GetChildren() do if old:IsA("Animation") then old:Destroy() end end
								for _, new in folder:GetChildren() do if new:IsA("Animation") then new:Clone().Parent = target end end
							end
						end
					end
					model:Destroy()
				end
			end
		end
	end
	local function apply(humanoid, desc, level)
		if typeof(desc) ~= "Instance" or not desc:IsA("HumanoidDescription") then error("Argument 1 missing or nil", level + 1) end
		local character = humanoid.Parent
		if not character then error("Humanoid::ApplyDescription() Humanoid must be parented to a model", level + 1) end
		local built = buildModel(desc, isR15(humanoid.RigType), level + 1)
		local function partOf(root, name)
			for _, c in root:GetChildren() do if c:IsA("BasePart") and c.Name == name then return c end end
			return nil
		end
		for _, newPart in built:GetChildren() do
			local old = newPart:IsA("BasePart") and newPart.Name ~= "HumanoidRootPart" and partOf(character, newPart.Name)
			if old then
				old.Color = newPart.Color
				if old:IsA("MeshPart") and newPart:IsA("MeshPart") then
					pcall(function() old.MeshId = newPart.MeshId end)
					pcall(function() old.TextureID = newPart.TextureID end)
				end
				old.Size = newPart.Size
				for _, child in newPart:GetChildren() do
					local mine = old:FindFirstChild(child.Name)
					if child:IsA("Attachment") then
						if mine and mine:IsA("Attachment") then mine.CFrame = child.CFrame else child:Clone().Parent = old end
					elseif child:IsA("Motor6D") then
						if mine and mine:IsA("Motor6D") then mine.C0 = child.C0; mine.C1 = child.C1 end
					elseif child:IsA("SpecialMesh") or child:IsA("SurfaceAppearance") then
						for _, prev in old:GetChildren() do if prev.ClassName == child.ClassName then prev:Destroy() end end
						child:Clone().Parent = old
					elseif child:IsA("Decal") and child.Name == "face" then
						local face = old:FindFirstChild("face")
						if face and face:IsA("Decal") then face.Texture = child.Texture end
					end
				end
			end
		end
		local newHumanoid = built:FindFirstChildOfClass("Humanoid")
		if newHumanoid then
			humanoid.HipHeight = newHumanoid.HipHeight
			for prop, name in SCALE_VALUES do
				local v = humanoid:FindFirstChild(name)
				if not v then v = GLOBALS.Instance.new("NumberValue"); v.Name = name; v.Parent = humanoid end
				v.Value = tonumber(get(desc, prop, SCALE_DEFAULTS[prop])) or SCALE_DEFAULTS[prop]
			end
		end
		for _, c in character:GetChildren() do
			if c:IsA("Accessory") or c:IsA("Shirt") or c:IsA("Pants") or c:IsA("ShirtGraphic") or c:IsA("BodyColors") then c:Destroy() end
		end
		for _, c in built:GetChildren() do
			if c:IsA("Accessory") then
				local handle = c:FindFirstChild("Handle")
				local weld = handle and handle:FindFirstChild("AccessoryWeld")
				local body = weld and weld.Part1 and partOf(character, weld.Part1.Name)
				if body then
					weld.Part1 = body
					handle.CFrame = body.CFrame * weld.C1 * weld.C0:Inverse()
					c.Parent = character
				end
			elseif c:IsA("Shirt") or c:IsA("Pants") or c:IsA("ShirtGraphic") or c:IsA("BodyColors") then
				c.Parent = character
			end
		end
		pcall(copyAnimations, character, desc)
		for _, c in humanoid:GetChildren() do if c:IsA("HumanoidDescription") then c:Destroy() end end
		local applied = desc:Clone()
		applied.Name = "HumanoidDescription"
		applied.Parent = humanoid
		built:Destroy()
	end
	function M.ApplyDescription(self, desc) apply(self, desc, 2) end
	M.ApplyDescriptionAsync = M.ApplyDescription
	function M.ApplyDescriptionReset(self, desc) apply(self, desc, 2) end
	M.ApplyDescriptionResetAsync = M.ApplyDescriptionReset
	function M.GetAppliedDescription(self)
		local applied = self:FindFirstChildOfClass("HumanoidDescription")
		if applied then return applied:Clone() end
		return GLOBALS.Instance.new("HumanoidDescription")
	end
end
                                    
local aliases = {}
for k, v in M do
	local lower = string.lower(string.sub(k, 1, 1)) .. string.sub(k, 2)
	if M[lower] == nil then aliases[lower] = v end
end
for k, v in aliases do M[k] = v end

local CALLBACK_PROPS = { OnServerInvoke = true, OnInvoke = true, OnClientInvoke = true, ProcessReceipt = true }

local SHARED_NAMES = {
	Fire = { BindableEvent = true }, Invoke = { BindableFunction = true }, Hit = {}, Play = { Sound = true }, Stop = { Sound = true },
	Close = {}, Event = { BindableEvent = true }, Completed = {}, Selected = {}, Ended = { Sound = true },
}
-- Method names that are also properties or children elsewhere: they only exist on these classes.
local CLASS_ONLY = { Sit = { Seat = true, VehicleSeat = true }, Chat = { Chat = true } }
InstMT.__index = function(self, key)
	local id = idOf(self)
	-- Roblox takes a number as its string (part[1] is the child named "1").
	if type(key) == "number" then key = tostring(key) end
	if type(key) ~= "string" then error("invalid key to Instance: " .. tostring(key), 2) end
	if key == "Parent" or key == "parent" then return wrap(N.parent(id)) end
	-- DataModel.workspace (deprecated lowercase alias of Workspace, still valid on Roblox).
	if key == "workspace" and N.cls(id) == "DataModel" then return GLOBALS.workspace end
	if (key == "Part0" or key == "Part1") and N.cls(id) == "WeldConstraint" then key ..= "Internal" end
	                                                                                                 
	local owners = SHARED_NAMES[key]
	if owners and not owners[N.cls(id)] then
		local child = N.find(id, key, false)
		if child then return wrap(child) end
	end
	local m = M[key]
	if CLASS_ONLY[key] and not CLASS_ONLY[key][N.cls(id)] then m = nil end
	if m or EVENTS[key] then
		-- Our method and signal tables serve every class; in Roblox a name the instance's class doesn't define is its
		-- child's (a part named "Lock", a model named "Play"), so a child of that name wins then.
		local cls = N.cls(id)
		if API_CLASSES[cls] and not apiFunction(cls, key) and not apiEvent(cls, key) then
			local child = N.find(id, key, false)
			if child then return wrap(child) end
		end
		if m then return m end
		return instSignal(id, key)
	end
	local ck = cap(key)
	if EVENTS[ck] then return instSignal(id, ck) end
	if apiEvent(N.cls(id), key) then return instSignal(id, key) end
	if CALLBACK_PROPS[key] then return callbacks[id] end
	local r = table.pack(N.get(id, key))
	if r[1] then return (dec(r, 2)) end
	local c = N.find(id, key, false)
	if c then return wrap(c) end
	-- game.Debris, game.HttpService...: on Roblox these services exist from the start, so indexing the DataModel by a
	-- service's name finds it.
	if N.cls(id) == "DataModel" then
		local s = N.service(key)
		if s then return wrap(s) end
	end
	return nil
end

InstMT.__newindex = function(self, key, value)
	local id = idOf(self)
	if type(key) == "number" then key = tostring(key) end
	if key == "Parent" or key == "parent" then
		local pid = nil
		if value ~= nil then
			pid = idOf(value)
			if not pid then error("Parent must be an Instance", 2) end
		end
		N.setparent(id, pid)
		return
	end
	if CALLBACK_PROPS[key] then
		callbacks[id] = value
		if key == "ProcessReceipt" and type(value) == "function" then startReceipts() end
		return
	end
	if (key == "Part0" or key == "Part1") and N.cls(id) == "WeldConstraint" then key ..= "Internal" end
	local out = { id, key, n = 2 }
	enc(out, value)
	N.set(table.unpack(out, 1, out.n))
end

InstMT.__tostring = function(self) return N.name(idOf(self)) end

local Instance = {}
function Instance.new(className, parent)
	if className == "TeleportOptions" then return GLOBALS.__TeleportOptions() end
	local id = N.new(tostring(className))
	local inst = wrap(id)
	if parent ~= nil then inst.Parent = parent end
	return inst
end

                                                                                                               
                                
                                                                                                               

local game = wrap(N.game())
GLOBALS.game = game
GLOBALS.Game = game
GLOBALS.workspace = wrap(N.service("Workspace"))
GLOBALS.Workspace = GLOBALS.workspace
GLOBALS.Instance = Instance
GLOBALS.Vector3 = Vector3
GLOBALS.Vector2 = Vector2
GLOBALS.CFrame = CFrame
GLOBALS.Color3 = Color3
GLOBALS.BrickColor = BrickColor
GLOBALS.UDim = UDim
GLOBALS.UDim2 = UDim2
GLOBALS.Ray = Ray
GLOBALS.Enum = Enum
GLOBALS.shared = {}
GLOBALS.NumberRange = { new = numberRange }
GLOBALS.Font = Font
local function sequence(a, b)
	if type(a) == "table" and a[1] then return { Keypoints = a } end
	return { Keypoints = { { Time = 0, Value = a, Envelope = 0 }, { Time = 1, Value = if b == nil then a else b, Envelope = 0 } } }
end
GLOBALS.NumberSequence = { new = sequence }
GLOBALS.ColorSequence = { new = sequence }
GLOBALS.NumberSequenceKeypoint = { new = function(t, v) return { Time = t, Value = v } end }
GLOBALS.ColorSequenceKeypoint = { new = function(t, v) return { Time = t, Value = v } end }
do
	local R3 = {}
	R3.__index = R3
	local function region(a, b)
		return setmetatable({ CFrame = cf((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2), Size = b - a, Min = a, Max = b }, R3)
	end
	-- Snaps outwards to the voxel grid, like Roblox's.
	function R3:ExpandToGrid(res)
		res = tonumber(res) or 4
		local a, b = self.Min, self.Max
		return region(Vector3.new(math.floor(a.X / res) * res, math.floor(a.Y / res) * res, math.floor(a.Z / res) * res),
			Vector3.new(math.ceil(b.X / res) * res, math.ceil(b.Y / res) * res, math.ceil(b.Z / res) * res))
	end
	R3.__tostring = function(self) return tostring(self.CFrame.Position) .. "; " .. tostring(self.Size) end
	GLOBALS.Region3 = { new = function(a, b) return region(a or Vector3.zero, b or Vector3.zero) end }
	-- Vector3int16 / Region3int16: integer cell coordinates (the legacy terrain API's).
	local V16 = {}
	V16.__index = V16
	local function v16(x, y, z)
		local function i(n) n = math.floor(tonumber(n) or 0); return math.clamp(n, -32768, 32767) end
		return setmetatable({ X = i(x), Y = i(y), Z = i(z) }, V16)
	end
	V16.__add = function(a, b) return v16(a.X + b.X, a.Y + b.Y, a.Z + b.Z) end
	V16.__sub = function(a, b) return v16(a.X - b.X, a.Y - b.Y, a.Z - b.Z) end
	V16.__eq = function(a, b) return a.X == b.X and a.Y == b.Y and a.Z == b.Z end
	V16.__tostring = function(a) return a.X .. ", " .. a.Y .. ", " .. a.Z end
	GLOBALS.Vector3int16 = { new = v16 }
	GLOBALS.Region3int16 = { new = function(a, b) return { Min = a or v16(0, 0, 0), Max = b or v16(0, 0, 0) } end }
end
GLOBALS.PhysicalProperties = { new = function(...) return { ... } end }
GLOBALS.TweenInfo = { new = function(t, s, d, rc, rev, dl) return { Time = t or 1, EasingStyle = s, EasingDirection = d, RepeatCount = rc or 0, Reverses = rev or false, DelayTime = dl or 0 } end }
GLOBALS.RaycastParams = { new = function() return { FilterDescendantsInstances = {}, FilterType = Enum.RaycastFilterType.Exclude, IgnoreWater = false } end }
GLOBALS.OverlapParams = GLOBALS.RaycastParams
do
	local DT = { __type = "DateTime" }
	local MONTHS = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" }
	local function fromMillis(ms)
		ms = math.floor(ms)
		return setmetatable({ UnixTimestamp = math.floor(ms / 1000), UnixTimestampMillis = ms }, DT)
	end
	local function fromParts(y, mo, d, h, mi, s, ms)
		return fromMillis(os.time({ year = y or 1970, month = mo or 1, day = d or 1, hour = h or 0, min = mi or 0, sec = s or 0 }) * 1000 + (ms or 0))
	end
	local function parts(self)
		local t = os.date("!*t", self.UnixTimestamp)
		return { Year = t.year, Month = t.month, Day = t.day, Hour = t.hour, Minute = t.min, Second = t.sec, Millisecond = self.UnixTimestampMillis % 1000 }
	end
	                                                                                               
	local function format(self, pattern)
		local p = parts(self)
		local values = {
			YYYY = string.format("%04d", p.Year), YY = string.format("%02d", p.Year % 100),
			MMMM = MONTHS[p.Month], MMM = string.sub(MONTHS[p.Month], 1, 3), MM = string.format("%02d", p.Month), M = tostring(p.Month),
			DD = string.format("%02d", p.Day), D = tostring(p.Day),
			HH = string.format("%02d", p.Hour), H = tostring(p.Hour),
			hh = string.format("%02d", (p.Hour + 11) % 12 + 1), h = tostring((p.Hour + 11) % 12 + 1),
			mm = string.format("%02d", p.Minute), m = tostring(p.Minute), ss = string.format("%02d", p.Second), s = tostring(p.Second),
			A = p.Hour < 12 and "AM" or "PM", a = p.Hour < 12 and "am" or "pm",
		}
		local out, i = {}, 1
		while i <= #pattern do
			local c = string.sub(pattern, i, i)
			local run = 1
			while string.sub(pattern, i + run, i + run) == c do run += 1 end
			local token = string.rep(c, run)
			table.insert(out, values[token] or token)
			i += run
		end
		return table.concat(out)
	end
	local methods = {
		ToUniversalTime = parts, ToLocalTime = parts,
		ToIsoDate = function(self) return os.date("!%Y-%m-%dT%H:%M:%SZ", self.UnixTimestamp) end,
		FormatUniversalTime = format, FormatLocalTime = format,
	}
	DT.__index = methods
	DT.__eq = function(a, b) return a.UnixTimestampMillis == b.UnixTimestampMillis end
	DT.__lt = function(a, b) return a.UnixTimestampMillis < b.UnixTimestampMillis end
	DT.__le = function(a, b) return a.UnixTimestampMillis <= b.UnixTimestampMillis end
	TYPES[DT] = "DateTime"
	GLOBALS.DateTime = {
		now = function() return fromMillis(N.epoch() * 1000) end,
		fromUnixTimestamp = function(s) return fromMillis(s * 1000) end,
		fromUnixTimestampMillis = fromMillis,
		fromUniversalTime = fromParts, fromLocalTime = fromParts,
		fromIsoDate = function(text)
			local y, mo, d, h, mi, s = string.match(text, "^(%d+)-(%d+)-(%d+)[T ]?(%d*):?(%d*):?(%d*)")
			if not y then return nil end
			return fromParts(tonumber(y), tonumber(mo), tonumber(d), tonumber(h) or 0, tonumber(mi) or 0, tonumber(s) or 0)
		end,
	}
end
local sharedG = {}
GLOBALS._G = sharedG

-- Model assets download off the script thread; the calling script waits (yields) like on Roblox, others keep running.
local function awaitAsset(assetId)
	if not coroutine.isyieldable() then return end
	while not N.assetready(assetId) do sleep(0.05) end
end

local moduleCache = {}
-- require(assetId): like Roblox, the public model's top-level ModuleScript named MainModule, loaded once per id.
local assetModules = {}
function GLOBALS.require(m)
	if type(m) == "number" or (type(m) == "string" and tonumber(m)) then
		local assetId = math.floor(tonumber(m))
		local main = assetModules[assetId]
		if not main then
			awaitAsset(assetId)
			local roots, why = N.loadasset(assetId)
			if not roots then error("require(" .. assetId .. "): " .. tostring(why), 2) end
			for _, rid in roots do
				if N.cls(rid) == "ModuleScript" and N.name(rid) == "MainModule" then main = rid break end
			end
			if not main then error("require(" .. assetId .. "): the asset has no ModuleScript named MainModule at its top level", 2) end
			assetModules[assetId] = main
		end
		return GLOBALS.require(wrap(main))
	end
	local id = m and idOf(m)
	if not id or N.cls(id) ~= "ModuleScript" then error("Attempted to call require with invalid argument(s).", 2) end
	local cached = moduleCache[id]
	if cached then
		if cached.loading then
			-- Another thread is still running the module (it yielded): wait for it, like Roblox.
			-- Only the thread that is loading it (a real cycle) gets the recursion error.
			if cached.thread == coroutine.running() then error("Requested module was required recursively", 2) end
			cached.done:Wait()
			if cached.failed then error("Requested module experienced an error while loading", 2) end
		end
		return cached.value
	end
	cached = { loading = true, thread = coroutine.running(), done = newSignal() }
	moduleCache[id] = cached
	local env = setmetatable({ script = m }, { __index = GLOBALS })
	local fn, err = N.loadscript(id, env)
	if not fn then
		moduleCache[id] = nil
		cached.loading, cached.failed = false, true
		cached.done:Fire()
		error("Requested module experienced an error while loading: " .. tostring(err), 2)
	end
	local sid = currentScript()
	local ok, value = pcall(fn)
	if not ok then
		moduleCache[id] = nil
		cached.loading, cached.failed = false, true
		cached.done:Fire()
		error("Requested module experienced an error while loading: " .. tostring(value), 2)
	end
	cached.loading = false
	cached.thread = nil
	cached.value = value
	cached.done:Fire()
	return value
end

local function runScript(sid)
	deadScripts[sid] = nil
	local env = setmetatable({ script = wrap(sid) }, { __index = GLOBALS })
	local fn, err = N.loadscript(sid, env)
	if not fn then
		N.log(2, scriptLabel(sid) .. ": " .. tostring(err))
		return
	end
	spawnThread(fn, sid)
end

local function stopScript(sid)
	deadScripts[sid] = true
	local conns = scriptConns[sid]
	if conns then
		for _, c in conns do c:Disconnect() end
		scriptConns[sid] = nil
	end
end

                                                                                                            
local function seatCreate(seat, player, humanoid)
	if typeof(humanoid) ~= "Instance" or not humanoid:IsA("Humanoid") then return end
	local character = humanoid.Parent
	if not character or character ~= player.Character or humanoid.Health <= 0 then return end
	if seat.Disabled or seat:FindFirstChild("SeatWeld") then return end
	local ok, current = pcall(function() return humanoid.SeatPart end)
	if ok and current then return end
	local root = character:FindFirstChild("HumanoidRootPart") or character:FindFirstChild("Torso")
	if not root then return end
	local turn = CFrame.Angles(-math.pi / 2, 0, 0)
	local r15 = character:FindFirstChild("LowerTorso") ~= nil
	local drop = r15 and (root.Size.Y / 2 + math.max(humanoid.HipHeight, 0) * 0.5) or 1.5
	local weld = Instance.new("Weld")
	weld.Name = "SeatWeld"
	weld.Part0 = seat
	weld.Part1 = root
	weld.C0 = CFrame.new(0, seat.Size.Y / 2, 0) * turn
	weld.C1 = CFrame.new(0, -drop, 0) * turn
	weld.Parent = seat
	pcall(function() seat.Occupant = humanoid end)
	pcall(function() humanoid.Sit = true end)
end

local function seatDestroy(seat, player)
	local weld = seat:FindFirstChild("SeatWeld")
	if not weld then return end
	local part = weld.Part1
	if part and player.Character and not part:IsDescendantOf(player.Character) then return end
	weld:Destroy()
	pcall(function() seat.Occupant = nil end)
	local humanoid = player.Character and player.Character:FindFirstChildOfClass("Humanoid")
	if humanoid then pcall(function() humanoid.Sit = false end) end
end

-- Roblox API members that uploaded games call and that had no implementation here (found by probing the public API dump).
do
	local function add(name, fn) if M[name] == nil then M[name] = fn end end
	local function playerOf(character)
		for _, player in M.GetPlayers(nil) do
			if player.Character == character then return player end
		end
		return nil
	end
	local function parts(root)
		local out = {}
		if root:IsA("BasePart") then table.insert(out, root) end
		for _, d in root:GetDescendants() do
			if d:IsA("BasePart") and d.ClassName ~= "Terrain" then table.insert(out, d) end
		end
		return out
	end

	add("Sit", function(seat, humanoid)
		if typeof(humanoid) ~= "Instance" then return end
		local player = humanoid.Parent and playerOf(humanoid.Parent)
		if player then seatCreate(seat, player, humanoid) end
	end)
	add("Activate", function(tool) instSignal(idOf(tool), "Activated"):Fire() end)
	add("Deactivate", function(tool) instSignal(idOf(tool), "Deactivated"):Fire() end)

	-- A model's box, oriented like its primary part (world axes without one).
	local function boundingBox(model)
		local primary = model:IsA("Model") and model.PrimaryPart
		local frame = primary and (primary.CFrame - primary.CFrame.Position) or CFrame.new()
		local inverse = frame:Inverse()
		local lo, hi
		for _, part in parts(model) do
			local at, half = part.CFrame, part.Size / 2
			for x = -1, 1, 2 do
				for y = -1, 1, 2 do
					for z = -1, 1, 2 do
						local p = inverse * (at * Vector3.new(half.X * x, half.Y * y, half.Z * z))
						lo = lo and Vector3.new(math.min(lo.X, p.X), math.min(lo.Y, p.Y), math.min(lo.Z, p.Z)) or p
						hi = hi and Vector3.new(math.max(hi.X, p.X), math.max(hi.Y, p.Y), math.max(hi.Z, p.Z)) or p
					end
				end
			end
		end
		if not lo then return CFrame.new(), Vector3.new() end
		return CFrame.new(frame * ((lo + hi) / 2)) * frame, hi - lo
	end
	add("GetBoundingBox", boundingBox)
	add("GetExtentsSize", function(model) local _, size = boundingBox(model) return size end)

	add("UrlEncode", function(_, text)
		return (string.gsub(tostring(text), "[^A-Za-z0-9]", function(c) return string.format("%%%02X", string.byte(c)) end))
	end)

	local function sunDirection()
		local lighting = game:GetService("Lighting")
		local angle = ((tonumber(lighting.ClockTime) or 14) - 6) / 24 * 2 * math.pi
		local tilt = math.rad((tonumber(lighting.GeographicLatitude) or 41.733) - 23.5)
		return Vector3.new(math.cos(angle), math.sin(angle) * math.cos(tilt), math.sin(angle) * math.sin(tilt)).Unit
	end
	add("GetSunDirection", sunDirection)
	add("GetMoonDirection", function() return -sunDirection() end)

	-- The server has no fonts: text is measured as half its height per character, wrapped to the frame.
	local function textSize(text, size, frame)
		local width, lines = 0, 0
		for line in string.gmatch(tostring(text) .. "\n", "([^\n]*)\n") do
			local w = (utf8.len(line) or #line) * size * 0.5
			local limit = frame and frame.X > 0 and frame.X or math.huge
			width = math.max(width, math.min(w, limit))
			lines += math.max(1, math.ceil(w / limit))
		end
		return Vector2.new(math.ceil(width), lines * size)
	end
	add("GetTextSize", function(_, text, size, _, frame) return textSize(text, size, frame) end)
	add("GetTextBoundsAsync", function(_, p) return textSize(p.Text, p.Size, p.Width and Vector2.new(p.Width, 0)) end)

	add("GetPlayingAnimationTracks", function() return {} end)
	add("GetStateEnabled", function() return true end)
	add("GetNetworkPing", function() return 0.05 end)
	add("IsVerified", function() return false end)
	add("ClearCharacterAppearance", function(player)
		local character = player.Character
		if not character then return end
		for _, child in character:GetChildren() do
			if child:IsA("Accessory") or child:IsA("Shirt") or child:IsA("Pants") or child:IsA("ShirtGraphic") then child:Destroy() end
		end
	end)
	add("Chat", function() end)
	add("CanUserChatAsync", function() return true end)
	add("CanUsersChatAsync", function() return true end)
	add("GetProductInfoAsync", function(self, ...) return M.GetProductInfo(self, ...) end)
	add("IsEdit", function() return false end)
	add("PreloadAsync", function(_, list, callback)
		if callback and type(list) == "table" then
			for _, item in list do callback(tostring(item), Enum.AssetFetchStatus.Success) end
		end
	end)
	add("SetTextureOffset", function() end)
	add("SetDesiredAngle", function(motor, angle) motor.DesiredAngle = angle motor.CurrentAngle = angle end)
	add("GetGroupsAsync", function() return {} end)
	add("GetGroupInfoAsync", function(_, id) return { Id = id, Name = "", Description = "", Roles = {} } end)
	add("GetTranslatorForPlayerAsync", function()
		return { LocaleId = "en-us", Translate = function(_, _, text) return text end, FormatByKey = function(_, key) return key end }
	end)

	-- Value types and library calls games use that did not exist.
	if V3m.Sign == nil then V3m.Sign = function(v) return Vector3.new(math.sign(v.X), math.sign(v.Y), math.sign(v.Z)) end end
	local v2index = V2.__index
	V2.__index = function(v, k)
		if k == "Cross" then return function(a, b) return a.X * b.Y - a.Y * b.X end end
		return v2index(v, k)
	end
	CFrame.lookAlong = CFrame.lookAlong or function(at, direction, up) return CFrame.lookAt(at, at + direction, up) end
	local oldRegion = GLOBALS.Region3.new
	GLOBALS.Region3.new = function(a, b)
		local region = oldRegion(a, b)
		function region:ExpandToGrid(resolution)
			local function down(v) return Vector3.new(math.floor(v.X / resolution) * resolution, math.floor(v.Y / resolution) * resolution, math.floor(v.Z / resolution) * resolution) end
			local function up(v) return Vector3.new(math.ceil(v.X / resolution) * resolution, math.ceil(v.Y / resolution) * resolution, math.ceil(v.Z / resolution) * resolution) end
			return GLOBALS.Region3.new(down(self.Min), up(self.Max))
		end
		return region
	end
	local function whole(v) return math.floor(tonumber(v) or 0) end
	GLOBALS.Vector3int16 = { new = function(x, y, z) return { X = whole(x), Y = whole(y), Z = whole(z) } end }
	GLOBALS.Vector2int16 = { new = function(x, y) return { X = whole(x), Y = whole(y) } end }
	GLOBALS.Region3int16 = { new = function(a, b) return { Min = a, Max = b } end }
	GLOBALS.Rect = { new = function(a, b, c, d)
		local min, max = if c == nil then a else Vector2.new(a, b), if c == nil then b else Vector2.new(c, d)
		return { Min = min, Max = max, Width = max.X - min.X, Height = max.Y - min.Y }
	end }
	GLOBALS.PathWaypoint = { new = function(position, action, label) return { Position = position, Action = action or Enum.PathWaypointAction.Walk, Label = label or "" } end }
	GLOBALS.CatalogSearchParams = { new = function() return { SearchKeyword = "", MinPrice = 0, MaxPrice = 2147483647, AssetTypes = {}, BundleTypes = {} } end }
	GLOBALS.SharedTable = { new = function(t) return t and table.clone(t) or {} end }
	local library = debug
	GLOBALS.debug = setmetatable({
		profilebegin = function() end, profileend = function() end,
		setmemorycategory = function() end, resetmemorycategory = function() end,
	}, { __index = library })
end

function __dispatch(kind, a, b, ...)
	if kind == "humanoid" then
		local humanoid = wrap(a)
		local player, tool = decAll(table.pack(...), 1)
		if not humanoid or not player or humanoid.Parent ~= player.Character then return end
		spawnThread(function()
			if b == "ServerEquipTool" then
				if typeof(tool) == "Instance" and tool:IsA("Tool") and tool:IsDescendantOf(player) then humanoid:EquipTool(tool) end
			else
				if b == "ServerBreakJoints" then pcall(function() humanoid.Parent:BreakJoints() end) end
				humanoid.Health = 0
			end
		end, nil)
		return
	end
	if kind == "seat" then
		local seat = wrap(a)
		local player, humanoid = decAll(table.pack(...), 1)
		if not seat or not player then return end
		spawnThread(function()
			if b == "create" then seatCreate(seat, player, humanoid) else seatDestroy(seat, player) end
		end, nil)
		return
	end
	if kind == "clientreply" then
		answerInvoke(a, b == "ok", decAll(table.pack(...), 1))
		return
	end
	if kind == "ev" then
		local s = signals[a]
		if not s then return end
		local sig = s[b]
		if sig then sig:Fire(decAll(table.pack(...), 1)) end
	elseif kind == "run" then
		runScript(a)
	elseif kind == "stop" then
		stopScript(a)
	elseif kind == "gone" then
		-- Destroy disconnects its events; the object itself (identity, attributes) stays until the host forgets it.
		signals[a] = nil
		callbacks[a] = nil
	elseif kind == "forget" then
		attributes[a] = nil
		proxies[a] = nil
	elseif kind == "invoke" then
		                                                                           
		local packed = table.pack(...)
		local player, i = dec(packed, 1)
		local peer, i2 = dec(packed, i)
		local invId, i3 = dec(packed, i2)
		spawnThread(function()
			local results
			-- A call made before the game's script has set OnServerInvoke waits for it, as on Roblox (which waits forever;
			-- here the caller is simply left unanswered after a minute).
			local cb, waited = callbacks[a], 0
			while not cb and waited < 60 do
				task.wait(0.1)
				waited += 0.1
				cb = callbacks[a]
			end
			if not cb then return end
			results = table.pack(pcall(cb, player, decAll(packed, i3)))
			local out = { a, peer, invId, results[1], n = 4 }
			if results[1] then
				for k = 2, results.n do enc(out, results[k]) end
			else
				out[5] = tostring(results[2]); out.n = 5
			end
			N.invokereply(table.unpack(out, 1, out.n))
		end, nil)
	end
end

function __close()
	local fns = closeFns
	closeFns = {}
	for _, item in fns do spawnThread(item.fn, item.sid) end
end

function __step(t, dt)
	now = t
	currentDt = dt
	if #deferred > 0 then
		local d = deferred
		deferred = {}
		for _, item in d do
			if item.co then resume(item.co, table.unpack(item.args, 1, item.args.n))
			else spawnThread(item.fn, item.sid) end
		end
	end
	if #sleepers > 0 then
		local due = {}
		local keep = {}
		for _, s in sleepers do
			if s.at <= now then table.insert(due, s) else table.insert(keep, s) end
		end
		sleepers = keep
		table.sort(due, function(x, y) return x.at < y.at end)
		for _, s in due do resume(s.co) end
	end
	local rs = N.service("RunService")
	local s = signals[rs]
	if s then
		if s.Stepped then s.Stepped:Fire(now, dt) end
		if s.PreSimulation then s.PreSimulation:Fire(dt) end
		if s.Heartbeat then s.Heartbeat:Fire(dt) end
		if s.PostSimulation then s.PostSimulation:Fire(dt) end
	end
end

function __stats()
	local n = 0
	for _ in proxies do n += 1 end
	return #sleepers, n
end
