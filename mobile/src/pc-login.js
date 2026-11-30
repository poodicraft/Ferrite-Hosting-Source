// Google sign-in page for the PC app (opened in the normal browser, because Google blocks sign-in inside apps).
import { initializeApp } from "firebase/app";
import { getAuth, signInWithPopup, GoogleAuthProvider, connectAuthEmulator } from "firebase/auth";

window.FBLogin = {
  async google(cfg) {
    const app = initializeApp({ apiKey: cfg.k, authDomain: cfg.a, projectId: cfg.p, appId: cfg.i });
    const auth = getAuth(app);
    if (cfg.e) connectAuthEmulator(auth, `http://${cfg.e}:9099`, { disableWarnings: true });
    const provider = new GoogleAuthProvider();
    provider.setCustomParameters({ prompt: "select_account" });
    const res = await signInWithPopup(auth, provider);
    const u = res.user;
    return { uid: u.uid, email: u.email, name: u.displayName, refreshToken: u.refreshToken };
  },
};
