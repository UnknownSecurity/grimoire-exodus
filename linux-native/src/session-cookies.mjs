import {CookieJar}from 'tough-cookie';

export class SessionCookies {
  #jar=new CookieJar();
  async header(url){return this.#jar.getCookieString(url);}
  async accept(url,values){
    const cookies=values??[];
    if(cookies.length>32)throw new Error('Too many response cookies.');
    for(const cookie of cookies)await this.#jar.setCookie(cookie,url,{ignoreError:true});
    const state=await this.#jar.serialize();
    if(state.cookies.length>128||JSON.stringify(state).length>64*1024){await this.#jar.removeAllCookies();throw new Error('Game cookie limit exceeded.');}
  }
  async clear(){await this.#jar.removeAllCookies();}
}
