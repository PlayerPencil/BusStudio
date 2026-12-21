<script setup lang="ts">
import {computed,ref} from 'vue'
import {Activity, Thermometer, Zap} from 'lucide-vue-next'
import Trend from '../Trend.vue'
import type {Profile,Sample} from '../bridge'
const p=defineProps<{profile:Profile,values:(number|null)[],history:Sample[],tick:number,connected:boolean,last:string}>()
const active=ref(0)
const speed=computed(()=>Math.max(0,Math.min(1,Math.abs(p.values[0]??0)/6000)))
const cards=[Activity,Thermometer,Zap]
const fmt=(i:number)=>p.values[i]==null?'—':Number(p.values[i]).toFixed([0,2,1,2][i])
</script>
<template><div class="motor-page">
<section class="surface rpm">
 <h3>轴转速 <small>rpm</small></h3>
 <svg viewBox="0 0 320 174" role="img" aria-label="电机转速">
 <path d="M44 142 A116 116 0 0 1 276 142" fill="none" stroke="var(--line)" stroke-width="15" stroke-linecap="round"/>
 <path d="M44 142 A116 116 0 0 1 276 142" fill="none" stroke="var(--brand)" stroke-width="15" stroke-linecap="round" pathLength="1" :stroke-dasharray="speed+' 1'"/>
 <g v-for="n in 31" :transform="'rotate('+((n-1)*6-90)+' 160 142)'"><path :d="n%5===1?'M160 40v12':'M160 40v5'" stroke="var(--muted)" stroke-width="1.5"/></g>
 <text x="160" y="132" text-anchor="middle" font-size="40" font-weight="bold">{{fmt(0)}}</text>
 <text x="44" y="169" text-anchor="middle">0</text><text x="276" y="169" text-anchor="middle">6000</text>
 </svg>
</section>
<div class="motor-data"><button v-for="(icon,i) in cards" :class="{picked:active===i+1}" @click="active=active===i+1?0:i+1">
 <span><component :is="icon" :size="18"/>{{profile.signals[i+1]?.name}}</span>
 <strong>{{fmt(i+1)}} <small>{{profile.signals[i+1]?.unit}}</small></strong></button>
 <div class="detail">点击读数切换趋势左轴　·　{{connected&&last?'更新于 '+last:'等待数据'}}</div>
</div>
<Trend :profile="profile" :history="history" :tick="tick" :left="active"/>
</div></template>
<style scoped>
.motor-page{display:grid;grid-template-columns:minmax(240px,32%) 1fr;grid-template-rows:minmax(210px,38%) minmax(290px,1fr);height:100%;gap:14px}
.rpm{display:flex;flex-direction:column;padding:18px}.rpm h3{justify-content:space-between}.rpm svg{min-height:0;flex:1;fill:var(--ink);font-family:Consolas,monospace}
.motor-data{display:grid;grid-template-columns:repeat(3,1fr);gap:10px;grid-template-rows:1fr auto}
.motor-data button{display:flex;flex-direction:column;gap:18px;border-radius:10px;padding:12px 5px;min-width:0;background:var(--panel)}
.motor-data span{display:flex;gap:6px;align-items:center;color:var(--muted)}.motor-data strong{font:600 clamp(21px,2.2vw,34px) Consolas}.motor-data small,.rpm small{font-size:14px;color:var(--muted);font-weight:400}
.motor-data .picked{border-color:var(--brand);color:var(--brand)}.detail{font-size:13px;color:var(--muted);padding-bottom:6px}.detail,.trend{grid-column:1/-1}
</style>