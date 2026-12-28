'use strict';

const english = new URLSearchParams(location.search).get('lang') === 'en';
if (english) {
  document.documentElement.lang = 'en';
  document.title = 'Electron · Sample form';
  document.querySelector('h1').textContent = 'Sample form';
  document.querySelector('p').textContent = 'Fictional data only. Nothing will be submitted.';
  const captions = ['Search', 'Username', 'Password'];
  document.querySelectorAll('label span').forEach((label, i) => { label.textContent = captions[i]; });
}
const password = document.querySelector('input[type=password]');
const counter = document.querySelector('p:last-child');
function updateLength() {
  counter.textContent = (english ? 'Password length ' : '密码长度 ') + password.value.length;
}
password.addEventListener('input', updateLength);
updateLength();
