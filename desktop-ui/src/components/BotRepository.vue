<script setup lang="ts">
import { Archive, LockKeyhole, Mail, UserRound } from "@lucide/vue";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import Silk from "./vue-bits/Silk.vue";
import { repositoryAccount, type RepositoryAccountState } from "../repositoryAccount";
import BotRepositoryWorkspace from './BotRepositoryWorkspace.vue';

const mode = ref<"login" | "register">("login");
const email = ref("");
const username = ref("");
const password = ref("");
const confirmPassword = ref("");
const remember = ref(false);
const savedEmail = ref("");
const busy = ref(true);
const notice = ref("");
const failed = ref(false);
const account = ref<RepositoryAccountState | null>(null);
const lifetime = new AbortController();
const savedMatches = computed(() => Boolean(account.value?.remembered && email.value.trim().toLowerCase() === savedEmail.value.toLowerCase()));
const canSubmit = computed(() => !busy.value && email.value.trim().length > 0 && (password.value.length > 0 || mode.value === "login" && savedMatches.value)
  && (mode.value === "login" || (password.value.length >= 12 && password.value === confirmPassword.value && /^[A-Za-z0-9_]{3,32}$/.test(username.value.trim()))));
watch(mode, () => { password.value = confirmPassword.value = ""; notice.value = ""; failed.value = false; });

async function perform(action: "state" | "login" | "register" | "logout" | "forget", autoLogin = false) {
  busy.value = true; notice.value = ""; failed.value = false;
  try {
    const task = repositoryAccount(action, action === "login" || action === "register"
      ? { email: email.value.trim(), username: username.value.trim(), password: password.value, remember: remember.value,
        useRemembered: action === "login" && !password.value && savedMatches.value } : {}, lifetime.signal);
    if (action === "login" || action === "register") password.value = confirmPassword.value = "";
    let result = await task;
    if (lifetime.signal.aborted) return;
    if (action === "state" && autoLogin && result.success && !result.authenticated && result.remembered && result.rememberedEmail) {
      result = await repositoryAccount("login", {
        email: result.rememberedEmail, remember: true, useRemembered: true
      }, lifetime.signal);
    }
    if (lifetime.signal.aborted) return;
    account.value = result;
    remember.value = Boolean(result.remembered); savedEmail.value = result.rememberedEmail || "";
    if (action === "state" || action === "logout") email.value = savedEmail.value;
    notice.value = result.message;
    failed.value = !result.success;
  } catch (error) {
    if (!lifetime.signal.aborted) { failed.value = true; notice.value = error instanceof Error ? error.message : "Could not connect to the repository."; }
  } finally { if (!lifetime.signal.aborted) busy.value = false; }
}
onMounted(() => { void perform("state", true); });
onBeforeUnmount(() => { lifetime.abort(); password.value = confirmPassword.value = ""; });
</script>

<template>
  <BotRepositoryWorkspace v-if="account?.authenticated && account.success" :account="account" :signing-out="busy" :account-notice="notice" @logout="perform('logout')" @session-expired="perform('state')" />
  <section v-else class="bot-repository" aria-labelledby="repository-title">
    <div class="repository-backdrop" aria-hidden="true">
      <Silk color="#65566f" sheen-color="#b5a4c6" :speed="0.35" :scale="1.3" :noise-intensity="0.5"
        :sheen="0.3" :glow="0" :intro="false" :dpr="1" :mouse-interaction="false" :click-ripple="false" />
    </div>
    <div class="repository-content">
      <header class="repository-heading">
        <Archive :size="23" :stroke-width="1.5" aria-hidden="true" />
        <h1 id="repository-title">Bot Repository</h1>
        <p>A shared home for community GBots.</p>
      </header>

      <div class="repository-auth" :class="{ registration: mode === 'register' && !account?.authenticated }" :aria-busy="busy">
        <div class="repository-modes" role="group" aria-label="Account access">
          <button type="button" :disabled="busy" :aria-pressed="mode === 'login'" @click="mode = 'login'">Log in</button>
          <button type="button" :disabled="busy" :aria-pressed="mode === 'register'" @click="mode = 'register'">Register</button>
        </div>

        <form @submit.prevent="perform(mode)">
          <h2>{{ mode === 'login' ? 'Welcome back' : 'Create your account' }}</h2>
          <p class="repository-form-description">{{ mode === 'login' ? 'Sign in to your repository account.' : 'Join the community and share your bots.' }}</p>
          <fieldset :disabled="busy">
            <template v-if="mode === 'register'">
            <label for="repository-username">Username</label>
            <div class="repository-input">
              <UserRound :size="16" aria-hidden="true" />
              <input id="repository-username" v-model="username" type="text" placeholder="Your public username" autocomplete="nickname" aria-describedby="repository-username-note" minlength="3" maxlength="32" pattern="[A-Za-z0-9_]{3,32}" required />
            </div>
            <p v-if="mode === 'register'" id="repository-username-note" class="repository-username-note">Choose a username different from your in-game name to protect your privacy.</p>
            </template>
            <label for="repository-email">Email</label>
            <div class="repository-input">
              <Mail :size="16" aria-hidden="true" />
              <input id="repository-email" v-model="email" type="email" placeholder="Your repository email" autocomplete="email" maxlength="254" required />
            </div>
            <label for="repository-password">Password</label>
            <div class="repository-input">
              <LockKeyhole :size="16" aria-hidden="true" />
              <input id="repository-password" v-model="password" type="password" :placeholder="mode === 'login' && savedMatches ? 'Saved password — enter to replace' : 'Your password'" :autocomplete="mode === 'login' ? 'current-password' : 'new-password'" :minlength="mode === 'register' ? 12 : 1" maxlength="128" :required="mode === 'register' || !savedMatches" />
            </div>
            <label v-if="mode === 'login'" class="repository-remember"><input v-model="remember" type="checkbox" @change="!remember && account?.remembered && perform('forget')" />Remember me</label>
            <p v-if="mode === 'login' && savedMatches" class="repository-username-note">Your saved password is available on this Windows account.</p>
            <template v-if="mode === 'register'">
              <label for="repository-confirm-password">Confirm password</label>
              <div class="repository-input">
                <LockKeyhole :size="16" aria-hidden="true" />
                <input id="repository-confirm-password" v-model="confirmPassword" type="password" placeholder="Repeat your password" autocomplete="new-password" minlength="12" maxlength="128" required />
              </div>
            </template>
            <p v-if="mode === 'register'" class="repository-username-note">Password: at least 12 characters. Username: 3–32 letters, numbers or underscores.</p>
            <p v-if="mode === 'register' && confirmPassword && password !== confirmPassword" class="repository-notice failed">Passwords must match.</p>
            <button class="repository-submit" type="submit" :disabled="!canSubmit">
              {{ busy ? 'Connecting…' : mode === 'login' ? 'Log in' : 'Create account' }}
            </button>
          </fieldset>
        </form>
        <p class="repository-footnote">Use your repository account, separate from your game account.</p>
        <p v-if="notice" class="repository-notice" :class="{ failed }" :role="failed ? 'alert' : 'status'">{{ notice }}</p>
        <button v-if="failed && !busy" class="repository-retry" type="button" @click="perform('state', true)">Retry connection</button>
        <p v-if="busy && !account" class="repository-footnote" role="status">Checking repository access…</p>
      </div>
    </div>
  </section>
</template>

<style scoped>
.bot-repository { position: relative; isolation: isolate; container-type: inline-size; height: 100%; min-height: 0; overflow: auto; border: 1px solid var(--border); border-radius: 10px; background: var(--surface-1); color: var(--text); }
.repository-backdrop { position: absolute; z-index: -1; inset: 0; overflow: hidden; pointer-events: none; opacity: .45; }
.repository-backdrop::after { position: absolute; inset: 0; content: ""; background: linear-gradient(180deg, rgba(17, 19, 23, .12), rgba(17, 19, 23, .65)); }
.repository-content { display: grid; grid-template-columns: minmax(180px, 240px) minmax(0, 350px); align-items: center; justify-content: center; gap: 30px; min-height: 100%; padding: 24px; }
.repository-heading { text-align: left; }
.repository-heading > svg { color: #c3b4ce; }
.repository-heading h1 { margin: 12px 0 8px; font-size: 29px; font-weight: 650; letter-spacing: -.7px; }
.repository-heading p { margin: 0; color: #c1bdc6; font-size: 12px; }
.repository-auth { width: 100%; max-width: 350px; padding: 22px; border: 1px solid #48434d; border-radius: 12px; background: rgba(21, 22, 27, .94); box-shadow: 0 16px 48px #0003; }
.repository-availability { display: flex; justify-content: center; align-items: center; gap: 6px; margin-bottom: 16px; color: #c3bdca; font-size: 11px; }
.repository-modes { display: grid; grid-template-columns: 1fr 1fr; gap: 3px; padding: 3px; border: 1px solid #35343b; border-radius: 7px; background: #111216; }
.repository-modes button { min-height: 30px; padding: 5px 12px; border: 1px solid transparent; border-radius: 5px; background: transparent; color: #a6a2ad; cursor: pointer; font-size: 12px; }
.repository-modes button[aria-pressed="true"] { border-color: #4b4852; background: #302e36; color: #f0edf3; }
.repository-modes button:hover { color: #f0edf3; }
.repository-auth h2 { margin: 19px 0 4px; font-size: 17px; font-weight: 600; letter-spacing: -.25px; }
.repository-form-description { margin: 0 0 17px; color: #aaa6b1; font-size: 11px; }
.repository-auth fieldset { min-width: 0; margin: 0; padding: 0; border: 0; }
.repository-auth label { display: block; margin: 12px 0 6px; color: #aaa6b1; font-size: 11px; }
.repository-input { display: flex; align-items: center; gap: 9px; height: 35px; padding: 0 10px; border: 1px solid #45414e; border-radius: 6px; background: #19191e; color: #a6a0af; }
.repository-input:focus-within { border-color: #b993ef; box-shadow: 0 0 0 1px #b993ef; }
.repository-input input { min-width: 0; width: 100%; border: 0; outline: none; background: transparent; color: var(--text); font: inherit; font-size: 12px; }
.repository-input input::placeholder { color: #85818e; opacity: 1; }
.repository-username-note { margin: 6px 0 0; color: #aaa6b1; font-size: 10px; line-height: 1.4; }
.repository-submit { width: 100%; min-height: 35px; margin-top: 20px; border: 1px solid #9270b8; border-radius: 6px; background: #715096; color: #fff; cursor: pointer; font-size: 12px; font-weight: 600; }
.repository-submit:disabled { border-color: #49464f; background: #34323a; color: #96919e; cursor: not-allowed; }
.repository-notice, .repository-account-note { color: #c7c0cf; font-size: 11px; line-height: 1.5; overflow-wrap: anywhere; }
.repository-notice.failed { color: #ffb3bd; }
.repository-retry { padding: 5px 0; border: 0; background: transparent; color: #d3b7f2; cursor: pointer; font-size: 11px; text-decoration: underline; }
.repository-footnote { margin: 15px 0 0; color: #aaa6b1; font-size: 10px; line-height: 1.5; text-align: center; }
@media (max-height: 650px) {
  .repository-content { padding: 16px; }
  .repository-auth { padding: 17px 20px; }
  .repository-availability { margin-bottom: 12px; }
  .repository-auth h2 { margin-top: 14px; }
  .repository-form-description { margin-bottom: 12px; }
  .repository-auth label { margin-top: 10px; }
  .repository-submit { margin-top: 16px; }
  .repository-footnote { margin-top: 12px; }
  .registration { padding: 14px 18px; }
  .registration label { margin: 8px 0 4px; }
  .registration .repository-input { height: 32px; }
  .registration .repository-submit { margin-top: 12px; }
}
@container (max-width: 600px) {
  .repository-content { grid-template-columns: minmax(0, 350px); gap: 18px; }
  .repository-heading { text-align: center; }
  .repository-heading h1 { margin-top: 6px; font-size: 23px; }
}
</style>

<style scoped>
.repository-auth label.repository-remember { display:flex; align-items:center; gap:8px; margin:12px 0 4px; font-size:12px; cursor:pointer; }
.repository-remember input { width:15px; height:15px; margin:0; accent-color:var(--accent); }
</style>
