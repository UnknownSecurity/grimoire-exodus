import { createApp } from "vue";
import { createPinia } from "pinia";
import App from "./App.vue";
import ToastOverlay from "./ToastOverlay.vue";
import "./styles.css";

const notificationDocument = location.search === "?notifications";
if (notificationDocument) document.documentElement.classList.add("notification-document");
createApp(notificationDocument ? ToastOverlay : App).use(createPinia()).mount("#app");
