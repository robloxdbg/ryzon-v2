'use strict';
                                                                   
                                                                   
                                                                                   
const I = [1, 1, 1];
const tables = [
  { Head: [.942,.942,.942], UpperTorso: [1.033,1.310,1.140], LowerTorso: [1.033,1.309,1.140],
    UpperArm: [1.129,1.342,1.132], LowerArm: [1.129,1.342,1.132], Hand: [1.066,1.174,1.231],
    UpperLeg: [1.023,1.506,1.023], LowerLeg: [1.023,1.506,1.023], Foot: [1.079,1.267,1.129] },
  { Head: [.896,.942,.896], UpperTorso: [.905,1.204,1.013], LowerTorso: [.986,1.004,1.013],
    UpperArm: [1.004,1.207,1.006], LowerArm: [1.004,1.207,1.006], RightUpperArm: [1.004,1.208,1.006], RightLowerArm: [1.004,1.208,1.006], Hand: [.948,1.174,1.094],
    UpperLeg: [.976,1.401,.909], LowerLeg: [.976,1.301,.909], Foot: [1.030,1.133,1.004] },
  { Head: [1.600,1.600,1.600], UpperTorso: [1.014,.814,.924], LowerTorso: [1.014,.814,.924],
    UpperArm: [1.121,.681,.968], LowerArm: [1.121,.681,.968], Hand: [1.390,.967,1.201],
    UpperLeg: [.978,.814,1.056], LowerLeg: [.978,.814,1.056], Foot: [1.404,.953,.931] },
  { Head: [1.600,1.600,1.600], UpperTorso: [1.156,.885,1.039], LowerTorso: [1.063,1.061,1.040],
    UpperArm: [1.261,.756,1.089], LowerArm: [1.261,.756,1.089], Hand: [1.564,.967,1.351],
    UpperLeg: [1.025,.875,1.188], LowerLeg: [1.025,.943,1.188], Foot: [1.471,1.065,1.047] },
];
const multiply = (a,b) => a.map((v,i)=>v*b[i]);
const divide = (a,b) => a.map((v,i)=>v/b[i]);
const lerp = (a,b,t) => a.map((v,i)=>v+(b[i]-v)*t);
const value = (s,k,d,min,max) => Number.isFinite(s?.[k]) ? Math.min(max,Math.max(min,s[k])) : d;
function scaleType(inst) { return inst?.children?.find(c=>c.Name==='AvatarPartScaleType')?.props.Value || 'Classic'; }
function lookup(name) {
  return tables.map(t=>t[name]||t[name.replace(/^(Left|Right)/,'')]||I);
}
                                                                 
                                                                                
                                                                             
                                                                           
function partScale(name,familyType,authoredType,s) {
  const [classicWide,classicNarrow,toClassicWide,toClassicNarrow]=lookup(name);
  const native=familyType==='ProportionsNormal'||familyType==='ProportionsSlender';
  const wide=native?divide(I,toClassicWide):classicWide;
  const narrow=native?divide(I,toClassicNarrow):classicNarrow;
  const authored=authoredType==='ProportionsNormal'?wide:authoredType==='ProportionsSlender'?narrow:I;
  return divide(lerp(I,lerp(wide,narrow,value(s,'proportion',0,0,1)),value(s,'bodyType',0,0,1)),authored);
}
function limbScale(name,type,s) {
  if(name==='HumanoidRootPart') return I.slice();
  const body=partScale(name,type,type,s);
  const base=name==='Head' ? Array(3).fill(value(s,'head',1,.5,2))
    : [value(s,'width',1,.5,2),value(s,'height',1,.5,2),value(s,'depth',1,.5,2)];
  return multiply(body,base);
}
function accessoryScale(name,limbType,handleType,s) {
                                                            
                                                                               
  const original=partScale(name,handleType,handleType,{});
  const desired=partScale(name,limbType,'Classic',s);
  const base=name==='Head'?Array(3).fill(value(s,'head',1,.5,2))
    : [value(s,'width',1,.5,2),value(s,'height',1,.5,2),value(s,'depth',1,.5,2)];
  return multiply(multiply(original,desired),base);
}
function apply(parts,s) {
  for(const [name,p] of Object.entries(parts)) {
    const factor=limbScale(name,scaleType(p.inst),s);
    p.avatarScale=factor;
    const original=p.inst?.children?.find(c=>c.Name==='OriginalSize')?.props.Value || p.size;
    p.size=multiply(original,factor);
    p.attach=Object.fromEntries(Object.entries(p.attach).map(([key,cf])=>{
      const inst=p.inst?.children?.find(c=>c.ClassName==='Attachment'&&c.Name===key);
      const origin=p.attachmentOverrides?.[key]?.p || inst?.children?.find(c=>c.Name==='OriginalPosition')?.props.Value || cf.p;
      return [key,{p:multiply(origin,factor),r:cf.r.slice()}];
    }));
  }
}
module.exports={limbScale,accessoryScale,scaleType,apply,multiply,partScale};
