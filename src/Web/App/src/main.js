import { mount } from 'svelte';
import App from './App.svelte';
import './css/index.css';
import './ui.js';

mount(App, { target: document.getElementById('app') });
