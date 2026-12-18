'use strict';
                                                                                
(function(root) {
  const f = Math.fround;
  const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
  const mix = (a,b,t) => f(a + f(f(b-a)*t));
  function at(keys, t, channel) {
    if (t <= keys[0][0]) return channel(keys[0]);
    for (let i=1;i<keys.length;i++) if(t <= keys[i][0]) {
      const a=keys[i-1],b=keys[i];
      return mix(channel(a),channel(b), f(f(t-a[0])/f(b[0]-a[0])));
    }
    return channel(keys[keys.length-1]);
  }
  function times() {
    const result=[0], step=f(f(1/31)-f(.00001));
    for(let i=1;i<32;i++) result.push(f(result[i-1]+step));
    return result;
  }
  const sampleTimes=times();
  function number(keys, lo=0, hi=Infinity, flip=false) {
    return sampleTimes.map(t=>{
      const v=at(keys,t,k=>k[1]),e=at(keys,t,k=>k[2]||0);
      const a=clamp(f(v-e),lo,hi),b=clamp(f(v+e),lo,hi);
      return flip ? [f(1-b),f(1-a)] : [a,b];
    });
  }
  function color(keys) {
    return sampleTimes.map(t=>[0,1,2].map(c=>at(keys,t,k=>k[1][c])));
  }
  function lookup(table,t) {
    const p=clamp(t,0,1)*31,i=Math.min(30,Math.floor(p));
    return table[i].map((v,c)=>mix(v,table[i+1][c],p-i));
  }
  function value(table,t,random) {
    const range=lookup(table,t);
    return mix(range[0],range[1],random);
  }
  function direction(dir, a, b) {
                                                                            
    const cross=(x,y)=>[x[1]*y[2]-x[2]*y[1],x[2]*y[0]-x[0]*y[2],x[0]*y[1]-x[1]*y[0]];
    const norm=v=>{const l=Math.hypot(...v)||1;return v.map(x=>x/l)};
    const axis=norm(dir),u=Math.abs(axis[1])>.5?[1,0,0]:[0,1,0];
    const side=norm(cross(axis,u)),up=norm(cross(axis,side));
    return axis.map((x,i)=>x*Math.cos(a)*Math.cos(b)+side[i]*Math.sin(a)*Math.cos(b)+up[i]*Math.sin(b));
  }
                                                                 
                                                                      
                                                                     
  const sparklesColor=[[0.0,[1,1,1]],[0.06666699796915054,[1,1,1]],[0.1333329975605011,[1,1,1]],[0.20000000298023224,[0.9019610285758972,0.8784310221672058,0.8784310221672058]],[0.2666670083999634,[0.7764710187911987,0.6666669845581055,0.6666669845581055]],[0.33333298563957214,[0.756862998008728,0.6117650270462036,0.6039220094680786]],[0.4000000059604645,[0.4313730001449585,0.4313730001449585,0.4745100140571594]],[0.4666669964790344,[0.513725996017456,0.4196079969406128,0.4000000059604645]],[0.5333330035209656,[0.47058799862861633,0.47843098640441895,0.513725996017456]],[0.6000000238418579,[0.49411800503730774,0.5921570062637329,0.4313730001449585]],[0.6666669845581055,[0.6862750053405762,0.5411760210990906,0.5294119715690613]],[0.7333329916000366,[0.6078429818153381,0.5803920030593872,0.513725996017456]],[0.800000011920929,[0.6196079850196838,0.5882350206375122,0.5411760210990906]],[0.8666669726371765,[0.6666669845581055,0.6117650270462036,0.5960779786109924]],[0.9333329796791077,[0.756862998008728,0.7294120192527771,0.7294120192527771]],[1.0,[0.9058820009231567,0.8862749934196472,0.8862749934196472]]];
                                                                         
  function integrate(p,v,accel,drag,dt) {
    dt=f(dt);const damping=f(Math.pow(2,-f(f(drag)*dt)));
    const halfDt2=f(f(.5*dt)*dt);
    for(let axis=0;axis<3;axis++) {
      const acceleration=f(accel[axis]||0),velocity=f(v[axis]);
      p[axis]=f(f(f(velocity*dt)+f(acceleration*halfDt2))+f(p[axis]));
      v[axis]=f(f(velocity+f(acceleration*dt))*damping);
    }
  }
                                                                  
  function rotation(initial,speed,remainingLife) {return f(f(initial)+f(f(speed)*f(remainingLife)));}
  const api={number,color,lookup,value,sampleTimes,direction,sparklesColor,integrate,rotation};
  if(typeof module==='object'&&module.exports) module.exports=api;
  else root.ParticleCurves=api;
})(typeof globalThis==='object'?globalThis:this);
