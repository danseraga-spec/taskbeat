import { createLibrary, defineComponent, Renderer } from '@openuidev/react-lang';
import { createElement as h } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { z } from 'zod/v4';
import { readFileSync, writeFileSync } from 'node:fs';

const Shelf = defineComponent({
  name:'Shelf', description:'Taskbeat library header and shortcuts',
  props:z.object({title:z.string(),color:z.string(),items:z.array(z.string())}),
  component:({props:p})=>h('section',{style:{'--gold':p.color}},
    h('header',null,'TASKBEAT / MIX',h('h1',null,p.title), h('b',null,'▶  Перемешать')),
    h('main',null,p.items.map(text=>h('div',{key:text},text))))
});
const library=createLibrary({components:[Shelf],root:'Shelf'});
const response=readFileSync('home.openui','utf8');
const html=renderToStaticMarkup(h(Renderer,{library,response,isStreaming:false}));
if(!html.includes('<h1>'))throw Error('OpenUI: no header');
writeFileSync('preview.html',`<!doctype html><meta charset="utf-8"><title>Taskbeat</title>
<style>body{background:black;color:white;font:16px Segoe UI}section{max-width:900px;margin:6vh auto;background:#101012;padding:24px;border-radius:20px}header{background:linear-gradient(120deg,#301D19,#A84C1D);padding:32px 32px 46px;border-radius:16px}h1{font-size:40px}b{background:var(--gold);color:black;border-radius:32px;padding:12px 24px}main{display:grid;grid-template-columns:repeat(3,1fr);gap:10px;margin-top:18px}div{background:#1c1c20;border-radius:10px;padding:20px}</style>`+html);
console.log("Taskbeat OpenUI preview ready");
