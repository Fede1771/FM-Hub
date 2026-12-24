export default async function stopBrowserHost() {
  try {
    const response=await fetch('http://127.0.0.1:9878/api/shutdown',{
      method:'POST',headers:{'X-FM-App':'1','Content-Type':'application/json'},body:'{}',
      signal:AbortSignal.timeout(5000),
    });
    if(!response.ok)throw new Error(`El servidor de pruebas no cerró (${response.status}).`);
  } catch(error) {
    if(error.cause?.code==='ECONNREFUSED')return;
    throw error;
  }
}
