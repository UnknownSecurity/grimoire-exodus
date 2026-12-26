import {randomUUID}from 'node:crypto';
export class GameAdmissions{
  #requests=new Map();
  create(session,signal){signal?.throwIfAborted();if(this.#requests.size>=64)throw new Error('Game bridge busy.');const id=randomUUID();this.#requests.set(id,{session,signal});return id;}
  admit(id,session){const request=this.#requests.get(id);return Boolean(request&&request.session===session&&!request.signal?.aborted);}
  release(id){this.#requests.delete(id);}
}
