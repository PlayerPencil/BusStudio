// Offline protocol vectors. Run with node devices/infypower-v108/test.cjs
const assert=require('node:assert/strict')
const vm=require('node:vm'),fs=require('node:fs')
const create=vm.runInNewContext(fs.readFileSync(__dirname+'/protocol.js','utf8')+'\ncreateProtocol')
const samples=require('./preview.json')
const rules=require('./device.json').sdk.queries
let time=0,state,approved=[],sent=0,queries=[],cancel=false
const sdk={connected:true,now:()=>time,publish:v=>state=v,start(){},stop(){},
 query:(rule,i)=>queries.push(rules[rule].id+i*rules[rule].step),
 authorize(frames){if(cancel)throw Error('取消');approved=frames},
 next(){sent++},discard(){}}
const p=create(sdk)
const tick=async(ms=60)=>{time+=ms;await p.onTick(time)}
const write=(addresses,mv=200000,ma=5000)=>p.onCommand('set',{addresses,mv,ma})
async function run(){
 await p.onCommand('start')
 for(let a=0;a<60;a++){await tick();assert.equal(queries[a],0x028400f0+a*256)}
 for(const extra of [{extended:false},{remote:true},{hex:'00'},{canId:0x0284f03c},{canId:0x0284ef03}])
   p.onFrame({...samples[0],...extra})
 samples.forEach(p.onFrame)
 p.onFrame({...samples[0],hex:'00000200F6004000'})
 await tick(250)
 assert.equal(state.modules.length,3)
 assert.equal(state.modules[0].temperature,-10)
 assert.equal(state.modules[1].voltage,750)
 assert(state.modules.every(n=>n.ready))
 for(const args of [[[0],900000],[[0],200000,30000],[[0,0]],[[3]]])await write(...args)
 sdk.readOnly=true;await write([0]);sdk.readOnly=false
 cancel=true;await write([0]);cancel=false
 assert.equal(sent,0)
 await write([0]);assert.equal(sent,1)
 assert.equal(approved[0].id,0x029c00f0)
 assert.equal(approved[0].hex,'00030D4000001388')
 const ack={canId:0x029cf000,extended:true,hex:approved[0].hex}
 p.onFrame(ack);await tick(250);assert.match(state.modules[0].result,/已确认/)
 await write([0,2]);assert.equal(sent,3);assert.equal(approved[1].id,0x029c02f0)
 p.onFrame({...ack,hex:'00030D4000001389'})
 await tick(1600);assert.match(state.modules[0].result,/差异/);assert.match(state.modules[2].result,/超时/)
 await write([0,1,2]);assert.equal(sent,6)
 await tick(12500);await write([1]);assert.equal(sent,6)
 await p.onCommand('stop');assert.equal(state.modules.length,0)
 console.log('PASS offline scan, decoding, limits, approvals, single/group/all writes, feedback and expiry')
}
run().catch(e=>{console.error(e);process.exitCode=1})
