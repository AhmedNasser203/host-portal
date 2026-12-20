import { createApp } from "vue";
import App from "./App.vue";
import "./app.css";

// The whole shell is one Vue app, mounted on <div id="root"> in index.html.
createApp(App).mount("#root");
